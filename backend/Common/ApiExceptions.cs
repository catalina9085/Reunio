namespace Reunio.Api.Common;

/// <summary>The requested resource doesn't exist (HTTP 404).</summary>
public class NotFoundException(string message) : Exception(message);

/// <summary>The request carries no usable identity, e.g. an access token without a subject claim (HTTP 401).</summary>
public class UnauthorizedException(string message) : Exception(message);

/// <summary>The user isn't allowed to do this, e.g. editing someone else's report (HTTP 403).</summary>
public class ForbiddenException(string message) : Exception(message);

/// <summary>The request is valid but conflicts with the current state (HTTP 409).</summary>
public class ConflictException(string message) : Exception(message);

/// <summary>The request content is invalid, e.g. wrongly typed photos or an expired ticket (HTTP 400).</summary>
public class BadRequestException(string message) : Exception(message);

/// <summary>A required dependency (e.g. Blob Storage) failed; the client may retry (HTTP 503).</summary>
public class DependencyFailureException(string message, Exception? inner = null) : Exception(message, inner);
