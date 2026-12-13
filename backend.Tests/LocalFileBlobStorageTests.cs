using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Integrations.Storage;

namespace Reunio.Api.Tests;

/// <summary>The development blob storage on a real (temporary) folder, which is deleted after every test.</summary>
public sealed class LocalFileBlobStorageTests : IDisposable
{
    private const BlobContainerKind Posts = BlobContainerKind.PostImages;

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-blob-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly string _canary;
    private readonly LocalFileBlobStorage _storage;

    public LocalFileBlobStorageTests()
    {
        _root = Path.Combine(_sandbox, "blobs");
        Directory.CreateDirectory(_sandbox);

        // A file next to the storage root: nothing the storage does may ever touch it.
        _canary = Path.Combine(_sandbox, "canary.txt");
        File.WriteAllText(_canary, "untouched");

        _storage = NewStorage();
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    private LocalFileBlobStorage NewStorage(
        long maxBytes = 8 * 1024 * 1024,
        string? publicBaseUrl = "http://localhost:5000",
        IHttpContextAccessor? accessor = null,
        IDataProtectionProvider? dataProtection = null,
        StorageOptions? storageOptions = null) => new(
            Options.Create(new LocalStorageOptions { RootPath = _root, PublicBaseUrl = publicBaseUrl }),
            Options.Create(storageOptions ?? new StorageOptions { MaxPhotoSizeBytes = maxBytes }),
            dataProtection ?? new EphemeralDataProtectionProvider(),
            accessor ?? new HttpContextAccessor());

    private static MemoryStream Bytes(params byte[] bytes) => new(bytes);

    private static string BlobName(int index = 0) => $"posts/{Guid.NewGuid():N}/{index}.jpg";

    private static async Task<byte[]> ReadAllAsync(Stream? stream)
    {
        Assert.NotNull(stream);
        await using (stream)
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            return buffer.ToArray();
        }
    }

    private string[] FilesUnderRoot() =>
        Directory.Exists(_root) ? Directory.GetFiles(_root, "*", SearchOption.AllDirectories) : [];

    // ---------- Store and retrieve ----------

    [Fact]
    public async Task A_stored_file_can_be_read_back_unchanged()
    {
        var name = BlobName();
        var content = TestFiles.Jpeg(1);

        await _storage.UploadAsync(Posts, name, new MemoryStream(content), "image/jpeg", CancellationToken.None);

        Assert.True(_storage.Exists(Posts, name));
        Assert.Equal(content, await ReadAllAsync(_storage.OpenRead(Posts, name)));
        Assert.StartsWith(_root, Assert.Single(FilesUnderRoot())); // inside the storage root, nowhere else
    }

    [Fact]
    public async Task Uploading_again_overwrites_like_azure_does()
    {
        var name = BlobName();

        await _storage.UploadAsync(Posts, name, Bytes(1, 2, 3), "image/jpeg", CancellationToken.None);
        await _storage.UploadAsync(Posts, name, Bytes(9, 9), "image/jpeg", CancellationToken.None);

        Assert.Equal(new byte[] { 9, 9 }, await ReadAllAsync(_storage.OpenRead(Posts, name)));
        Assert.Single(FilesUnderRoot());
    }

    [Fact]
    public async Task A_stream_that_cannot_seek_is_stored_too()
    {
        var name = BlobName();
        var content = TestFiles.Png(2);

        await _storage.UploadAsync(Posts, name, new NonSeekableStream(content), "image/png", CancellationToken.None);

        Assert.Equal(content, await ReadAllAsync(_storage.OpenRead(Posts, name)));
    }

    [Fact]
    public async Task The_two_containers_are_separate()
    {
        var name = BlobName();

        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);

        Assert.False(_storage.Exists(BlobContainerKind.ProfileImages, name));
        Assert.Null(_storage.OpenRead(BlobContainerKind.ProfileImages, name));
    }

    [Fact]
    public void A_missing_blob_reads_as_null()
    {
        Assert.Null(_storage.OpenRead(Posts, BlobName()));
        Assert.False(_storage.Exists(Posts, BlobName()));
    }

    [Theory]
    [InlineData("posts/0123456789abcdef0123456789abcdef/0.jpg")]
    [InlineData("drafts/0123456789abcdef0123456789abcdef/fedcba9876543210fedcba9876543210/3.webp")]
    [InlineData("avatar-1_final.v2.png")]
    public async Task The_blob_names_the_application_generates_are_accepted(string name)
    {
        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);

        Assert.True(_storage.Exists(Posts, name));
    }

    [Fact]
    public async Task Concurrent_uploads_of_one_blob_leave_one_complete_file_and_no_temporary_files()
    {
        var name = BlobName();
        var candidates = Enumerable.Range(0, 8).Select(index => TestFiles.Jpeg(index)).ToList();

        await Task.WhenAll(candidates.Select(content =>
            _storage.UploadAsync(Posts, name, new MemoryStream(content), "image/jpeg", CancellationToken.None)));

        var stored = await ReadAllAsync(_storage.OpenRead(Posts, name));
        Assert.Contains(candidates, candidate => candidate.SequenceEqual(stored));
        Assert.Single(FilesUnderRoot());
    }

    // ---------- Copy ----------

    [Fact]
    public async Task Copy_duplicates_the_blob_and_overwrites_the_destination()
    {
        var source = BlobName();
        var destination = BlobName();

        await _storage.UploadAsync(Posts, source, Bytes(1, 2, 3), "image/jpeg", CancellationToken.None);
        await _storage.UploadAsync(Posts, destination, Bytes(7), "image/jpeg", CancellationToken.None);

        await _storage.CopyAsync(Posts, source, destination, CancellationToken.None);
        await _storage.CopyAsync(Posts, source, destination, CancellationToken.None); // repeating is harmless

        Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(_storage.OpenRead(Posts, destination)));
        Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(_storage.OpenRead(Posts, source)));
    }

    [Fact]
    public async Task Copying_a_missing_source_throws()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => _storage.CopyAsync(Posts, BlobName(), BlobName(), CancellationToken.None));

        Assert.Empty(FilesUnderRoot());
    }

    [Fact]
    public async Task Copying_a_blob_onto_itself_keeps_it()
    {
        var name = BlobName();
        await _storage.UploadAsync(Posts, name, Bytes(4, 5), "image/jpeg", CancellationToken.None);

        await _storage.CopyAsync(Posts, name, name, CancellationToken.None);

        Assert.Equal(new byte[] { 4, 5 }, await ReadAllAsync(_storage.OpenRead(Posts, name)));
    }

    // ---------- Delete ----------

    [Fact]
    public async Task A_deleted_blob_is_gone()
    {
        var name = BlobName();
        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);

        await _storage.DeleteAsync(Posts, name, CancellationToken.None);

        Assert.False(_storage.Exists(Posts, name));
        Assert.Empty(FilesUnderRoot());
    }

    [Fact]
    public async Task Deleting_something_that_does_not_exist_succeeds_silently()
    {
        await _storage.DeleteAsync(Posts, BlobName(), CancellationToken.None); // folder doesn't exist either

        var name = BlobName();
        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);
        await _storage.DeleteAsync(Posts, name, CancellationToken.None);
        await _storage.DeleteAsync(Posts, name, CancellationToken.None); // second time: still fine
    }

    [Fact]
    public async Task Deleting_removes_emptied_folders_but_not_the_container_or_busy_folders()
    {
        var userId = Guid.NewGuid().ToString("N");
        var first = $"drafts/{userId}/{Guid.NewGuid():N}/0.jpg";
        var second = $"drafts/{userId}/{Guid.NewGuid():N}/0.jpg";
        await _storage.UploadAsync(Posts, first, Bytes(1), "image/jpeg", CancellationToken.None);
        await _storage.UploadAsync(Posts, second, Bytes(2), "image/jpeg", CancellationToken.None);

        await _storage.DeleteAsync(Posts, first, CancellationToken.None);

        Assert.True(_storage.Exists(Posts, second)); // the sibling and the shared parents survive
        Assert.False(Directory.Exists(Path.GetDirectoryName(Path.Combine(_root, "post-images", first.Replace('/', Path.DirectorySeparatorChar)))));

        await _storage.DeleteAsync(Posts, second, CancellationToken.None);

        Assert.True(Directory.Exists(Path.Combine(_root, "post-images"))); // the container itself is never removed
        Assert.False(Directory.Exists(Path.Combine(_root, "post-images", "drafts")));
    }

    // ---------- Paths ----------

    public static TheoryData<string> UnsafeNames =>
    [
        "",
        "   ",
        "../canary.txt",
        "../../canary.txt",
        "posts/../../canary.txt",
        "posts/../x.jpg",
        "..",
        ".",
        "posts/./x.jpg",
        "/x.jpg",
        "/etc/passwd",
        "posts//x.jpg",
        "posts/",
        "posts\\x.jpg",
        "..\\canary.txt",
        "C:/Windows/x.jpg",
        "C:x.jpg",
        "posts/x.jpg:hidden-stream",
        "posts/.hidden.jpg",
        "posts/.upload-0123.tmp",
        "posts/x.jpg.",
        "posts/x.jpg ",
        "posts/CON.jpg",
        "posts/nul",
        "posts/com1.txt",
        "posts/%2e%2e/x.jpg",
        "posts/x y.jpg",
        "posts/x\0.jpg",
        "posts/x\n.jpg",
        "posts/ünïcode.jpg",
        "posts/x*.jpg",
        "posts/x?.jpg",
        "\\\\server\\share\\x.jpg",
        "file:///etc/passwd",
    ];

    [Fact]
    public void A_blob_name_over_the_length_limit_is_rejected()
    {
        var tooLong = "posts/" + new string('a', 256) + ".jpg";

        Assert.Throws<ArgumentException>(() => _storage.Exists(Posts, tooLong));
    }

    [Theory]
    [MemberData(nameof(UnsafeNames))]
    public async Task Unsafe_blob_names_are_rejected_by_every_operation_and_touch_nothing(string name)
    {
        var good = BlobName();
        await _storage.UploadAsync(Posts, good, Bytes(1), "image/jpeg", CancellationToken.None);
        var before = FilesUnderRoot();

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => _storage.CopyAsync(Posts, good, name, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => _storage.CopyAsync(Posts, name, good, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => _storage.DeleteAsync(Posts, name, CancellationToken.None));
        Assert.ThrowsAny<ArgumentException>(() => _storage.GetReadUri(Posts, name, TimeSpan.FromMinutes(5)));
        Assert.ThrowsAny<ArgumentException>(() => _storage.OpenRead(Posts, name));
        Assert.ThrowsAny<ArgumentException>(() => _storage.Exists(Posts, name));

        Assert.Equal(before, FilesUnderRoot());
        Assert.Equal("untouched", await File.ReadAllTextAsync(_canary));
        Assert.Equal(new[] { _canary }, Directory.GetFiles(_sandbox));
        Assert.Equal(new[] { "blobs" }, Directory.GetDirectories(_sandbox).Select(Path.GetFileName));
    }

    [Fact]
    public async Task An_unknown_container_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _storage.UploadAsync((BlobContainerKind)99, BlobName(), Bytes(1), "image/jpeg", CancellationToken.None));
    }

    // ---------- Content and size ----------

    [Fact]
    public async Task Empty_content_is_rejected_and_leaves_nothing_behind()
    {
        await Assert.ThrowsAsync<InvalidDataException>(
            () => _storage.UploadAsync(Posts, BlobName(), new MemoryStream(), "image/jpeg", CancellationToken.None));

        Assert.Empty(FilesUnderRoot());
    }

    [Fact]
    public async Task Content_over_the_size_limit_is_rejected_and_the_existing_blob_is_unchanged()
    {
        var storage = NewStorage(maxBytes: 100);
        var name = BlobName();
        await storage.UploadAsync(Posts, name, new MemoryStream(new byte[100]), "image/jpeg", CancellationToken.None); // exactly the limit

        await Assert.ThrowsAsync<InvalidDataException>(
            () => storage.UploadAsync(Posts, name, new MemoryStream(new byte[101]), "image/jpeg", CancellationToken.None));

        Assert.Equal(100, (await ReadAllAsync(storage.OpenRead(Posts, name))).Length);
        Assert.Single(FilesUnderRoot()); // no temporary file left
    }

    [Fact]
    public async Task A_missing_or_unreadable_stream_and_a_blank_content_type_are_rejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => _storage.UploadAsync(Posts, BlobName(), null!, "image/jpeg", CancellationToken.None));

        var writeOnly = new WriteOnlyStream();
        await Assert.ThrowsAsync<ArgumentException>(
            () => _storage.UploadAsync(Posts, BlobName(), writeOnly, "image/jpeg", CancellationToken.None));

        foreach (var contentType in new[] { "", "  ", new string('x', 101) })
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => _storage.UploadAsync(Posts, BlobName(), Bytes(1), contentType, CancellationToken.None));
        }

        Assert.Empty(FilesUnderRoot());
    }

    [Fact]
    public async Task A_failing_source_stream_leaves_no_temporary_file()
    {
        await Assert.ThrowsAsync<IOException>(
            () => _storage.UploadAsync(Posts, BlobName(), new FailingStream(), "image/jpeg", CancellationToken.None));

        Assert.Empty(FilesUnderRoot());
    }

    [Fact]
    public async Task A_cancelled_upload_leaves_no_file()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _storage.UploadAsync(Posts, BlobName(), Bytes(1, 2), "image/jpeg", cancelled.Token));

        Assert.Empty(FilesUnderRoot());
    }

    // ---------- Read URLs ----------

    [Fact]
    public async Task A_read_url_serves_the_blob_and_reveals_neither_the_path_nor_the_blob_name()
    {
        var name = BlobName();
        var content = TestFiles.Jpeg(3);
        await _storage.UploadAsync(Posts, name, new MemoryStream(content), "image/jpeg", CancellationToken.None);

        var uri = _storage.GetReadUri(Posts, name, TimeSpan.FromMinutes(15));

        Assert.StartsWith("http://localhost:5000/dev-blobs/", uri.ToString());
        Assert.DoesNotContain(_sandbox, Uri.UnescapeDataString(uri.ToString()), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("post-images", uri.ToString());
        Assert.DoesNotContain(name, Uri.UnescapeDataString(uri.ToString()));

        var token = uri.Segments[^1];
        var served = _storage.OpenReadByToken(token);
        Assert.NotNull(served);
        Assert.Equal("image/jpeg", served.Value.ContentType);
        Assert.Equal(content, await ReadAllAsync(served.Value.Content));
    }

    [Theory]
    [InlineData("a.png", "image/png")]
    [InlineData("a.webp", "image/webp")]
    [InlineData("a.bin", "application/octet-stream")]
    public async Task The_content_type_comes_from_the_extension(string name, string expected)
    {
        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);
        var token = _storage.GetReadUri(Posts, name, TimeSpan.FromMinutes(1)).Segments[^1];

        var served = _storage.OpenReadByToken(token);

        Assert.NotNull(served);
        using (served.Value.Content)
        {
            Assert.Equal(expected, served.Value.ContentType);
        }
    }

    [Fact]
    public async Task Forged_expired_foreign_and_dangling_tokens_serve_nothing()
    {
        var name = BlobName();
        await _storage.UploadAsync(Posts, name, Bytes(1), "image/jpeg", CancellationToken.None);
        var token = _storage.GetReadUri(Posts, name, TimeSpan.FromMinutes(5)).Segments[^1];

        Assert.Null(_storage.OpenReadByToken(null));
        Assert.Null(_storage.OpenReadByToken(""));
        Assert.Null(_storage.OpenReadByToken("not-a-token"));
        Assert.Null(_storage.OpenReadByToken("../canary.txt"));
        Assert.Null(_storage.OpenReadByToken(token[..^4] + (token.EndsWith("AAAA") ? "BBBB" : "AAAA"))); // tampered
        Assert.Null(NewStorage().OpenReadByToken(token)); // another key ring

        var dangling = _storage.GetReadUri(Posts, BlobName(), TimeSpan.FromMinutes(5)).Segments[^1];
        Assert.Null(_storage.OpenReadByToken(dangling)); // the blob doesn't exist

        var shortLived = _storage.GetReadUri(Posts, name, TimeSpan.FromMilliseconds(1)).Segments[^1];
        await Task.Delay(100);
        Assert.Null(_storage.OpenReadByToken(shortLived)); // expired
    }

    [Fact]
    public void The_url_origin_follows_the_request_when_no_base_url_is_configured()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("10.0.2.2", 5000);
        var storage = NewStorage(publicBaseUrl: null, accessor: new HttpContextAccessor { HttpContext = context });

        var uri = storage.GetReadUri(Posts, BlobName(), TimeSpan.FromMinutes(1));

        Assert.StartsWith("http://10.0.2.2:5000/dev-blobs/", uri.ToString());
    }

    [Fact]
    public void Without_a_request_and_without_a_base_url_there_is_no_origin_to_use()
    {
        var storage = NewStorage(publicBaseUrl: null);

        Assert.Throws<InvalidOperationException>(() => storage.GetReadUri(Posts, BlobName(), TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void A_read_url_needs_a_positive_lifetime()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _storage.GetReadUri(Posts, BlobName(), TimeSpan.Zero));
    }

    // ---------- Configuration ----------

    [Fact]
    public void A_relative_root_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => new LocalFileBlobStorage(
            Options.Create(new LocalStorageOptions { RootPath = "App_Data/blobs" }),
            Options.Create(new StorageOptions()),
            new EphemeralDataProtectionProvider(),
            new HttpContextAccessor()));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("C:")]
    public void An_unsafe_container_name_is_rejected(string container)
    {
        Assert.Throws<InvalidOperationException>(() =>
            NewStorage(storageOptions: new StorageOptions { PostImagesContainer = container }));
    }

    [Fact]
    public void The_two_containers_cannot_share_a_folder()
    {
        Assert.Throws<InvalidOperationException>(() => NewStorage(
            storageOptions: new StorageOptions { PostImagesContainer = "same", ProfileImagesContainer = "SAME" }));
    }

    // ---------- Stream doubles ----------

    private sealed class NonSeekableStream(byte[] content) : Stream
    {
        private readonly MemoryStream _inner = new(content);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class WriteOnlyStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }
    }

    private sealed class FailingStream : Stream
    {
        private int _reads;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_reads++ == 0)
            {
                buffer[offset] = 1;
                return 1; // a first chunk is written to the temporary file, then the source breaks
            }

            throw new IOException("The source broke.");
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
