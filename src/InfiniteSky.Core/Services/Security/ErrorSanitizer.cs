using System.Text.RegularExpressions;

namespace InfiniteSky.Core.Services.Security;

/// <summary>
/// Redacts sensitive query parameters and authorization header values from log entries
/// and user-facing error messages.
/// </summary>
public static partial class ErrorSanitizer
{
    public static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        var redacted = SensitiveQueryParamRegex().Replace(message, "$1=[REDACTED]");
        redacted = AuthorizationHeaderRegex().Replace(redacted, "$1: [REDACTED]");
        redacted = DiscogsTokenRegex().Replace(redacted, "$1=[REDACTED]");
        return redacted;
    }

    public static string SanitizeException(Exception? ex)
    {
        if (ex == null)
            return string.Empty;

        return SanitizeMessage(ex.ToString());
    }

    [GeneratedRegex(
        @"(?<![\p{L}\p{N}_])(api_key|apikey|access_token|token|client|secret|password|passphrase)=([^&\s""'<>]+)",
        RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex SensitiveQueryParamRegex();

    [GeneratedRegex(
        @"(Authorization)\s*:\s*[^\r\n""']+",
        RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex AuthorizationHeaderRegex();

    [GeneratedRegex(
        @"(Discogs\s+token)=([^\s""',;]+)",
        RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex DiscogsTokenRegex();
}
