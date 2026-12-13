using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;

namespace Reunio.Api.Services.Analysis;

public sealed class AnalysisTicketService : IAnalysisTicketService
{
    private const string Purpose = "Reunio.AnalysisTicket.v1";
    private const string InvalidMessage = "The analysis is invalid or has expired. Please analyze the report again.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly ITimeLimitedDataProtector _protector;
    private readonly TimeProvider _time;
    private readonly StorageOptions _storage;
    private readonly ILogger<AnalysisTicketService> _logger;

    public AnalysisTicketService(
        IDataProtectionProvider dataProtection,
        IOptions<StorageOptions> storage,
        TimeProvider time,
        ILogger<AnalysisTicketService> logger)
    {
        _protector = dataProtection.CreateProtector(Purpose).ToTimeLimitedDataProtector();
        _storage = storage.Value;
        _time = time;
        _logger = logger;
    }

    public string Issue(AnalysisSession session)
    {
        var json = JsonSerializer.Serialize(session, JsonOptions);
        return _protector.Protect(json, session.ExpiresAt);
    }

    public AnalysisSession Read(string ticket, Guid userId)
    {
        string json;
        try
        {
            // Throws CryptographicException when tampered with, malformed or expired.
            json = _protector.Unprotect(ticket);
        }
        catch (CryptographicException)
        {
            throw new BadRequestException(InvalidMessage);
        }

        AnalysisSession? session;
        try
        {
            session = JsonSerializer.Deserialize<AnalysisSession>(json, JsonOptions);
        }
        catch (JsonException)
        {
            session = null;
        }

        if (session?.Form is null || session.AnalysisId == Guid.Empty)
        {
            throw new BadRequestException(InvalidMessage);
        }

        if (session.UserId != userId)
        {
            // Someone presented another user's ticket. Same answer as any invalid ticket.
            _logger.LogWarning("An analysis ticket was presented by a different user.");
            throw new BadRequestException(InvalidMessage);
        }

        if (session.ExpiresAt <= _time.GetUtcNow())
        {
            throw new BadRequestException(InvalidMessage);
        }

        // Defence in depth: staged photos must be exactly the ones this analysis uploaded.
        var stagedPrefix = StagedPrefix(_storage, session.UserId, session.AnalysisId);
        if (session.Photos.Any(photo => !photo.BlobName.StartsWith(stagedPrefix, StringComparison.Ordinal)))
        {
            _logger.LogWarning("An analysis ticket referenced blobs outside its staging folder.");
            throw new BadRequestException(InvalidMessage);
        }

        return session;
    }

    public bool TryRead(string? ticket, Guid userId, out AnalysisSession? session)
    {
        session = null;

        if (string.IsNullOrWhiteSpace(ticket))
        {
            return false;
        }

        try
        {
            // Delegates to Read: signature, expiry, owner and staging-folder checks are exactly the same.
            session = Read(ticket, userId);
            return true;
        }
        catch (BadRequestException)
        {
            return false;
        }
    }

    /// <summary>drafts/{userId}/{analysisId}/ (with the configured prefix).</summary>
    public static string StagedPrefix(StorageOptions storage, Guid userId, Guid analysisId) =>
        $"{storage.DraftsPrefix}{userId:N}/{analysisId:N}/";
}
