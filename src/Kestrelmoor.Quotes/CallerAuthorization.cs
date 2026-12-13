using System.Text;
using System.Text.Json;

namespace Kestrelmoor.Quotes;

/// <summary>
/// Second line of defence after Easy Auth. Easy Auth proves the token is valid and meant for this API,
/// but any identity in the tenant can get such a token. Here we also check WHAT the caller may do:
///   - an app or agent (client credentials, managed identity) needs the app role Quotes.Invoke;
///   - a signed-in user (Copilot Studio connector, SPFx) needs the delegated scope Quotes.Read.
/// Easy Auth passes the validated claims in the X-MS-CLIENT-PRINCIPAL header (base64 JSON).
/// </summary>
public static class CallerAuthorization
{
    public const string HeaderName = "X-MS-CLIENT-PRINCIPAL";
    public const string AppRole = "Quotes.Invoke";
    public const string DelegatedScope = "Quotes.Read";

    private static readonly HashSet<string> RoleClaimTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "roles",
        "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
    };

    private static readonly HashSet<string> ScopeClaimTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "scp",
        "http://schemas.microsoft.com/identity/claims/scope",
    };

    /// <param name="allowedCallerObjectIds">
    /// Explicit allow-list of service principal object IDs (app setting Quotes__AllowedCallerObjectIds).
    /// Takes effect immediately, unlike a new app role, which only appears in tokens issued after the
    /// assignment (managed identity tokens are cached for up to 24 hours).
    /// </param>
    public static AuthorizationResult Check(string? clientPrincipalHeader, IReadOnlySet<string>? allowedCallerObjectIds = null)
    {
        if (string.IsNullOrWhiteSpace(clientPrincipalHeader))
            return AuthorizationResult.Deny("No caller identity (request did not come through Easy Auth).");

        ClientPrincipal? principal;
        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(clientPrincipalHeader));
            principal = JsonSerializer.Deserialize<ClientPrincipal>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return AuthorizationResult.Deny("Caller identity header is malformed.");
        }

        var claims = principal?.Claims ?? [];
        var roleType = principal?.Role_Typ;

        var hasAppRole = claims.Any(c =>
            (RoleClaimTypes.Contains(c.Typ) || string.Equals(c.Typ, roleType, StringComparison.OrdinalIgnoreCase))
            && string.Equals(c.Val, AppRole, StringComparison.Ordinal));
        if (hasAppRole)
            return AuthorizationResult.Allow($"app role {AppRole}");

        var hasScope = claims.Any(c =>
            ScopeClaimTypes.Contains(c.Typ)
            && c.Val.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(DelegatedScope, StringComparer.Ordinal));
        if (hasScope)
            return AuthorizationResult.Allow($"delegated scope {DelegatedScope}");

        var oid = claims.FirstOrDefault(c => c.Typ.EndsWith("objectidentifier", StringComparison.OrdinalIgnoreCase) || c.Typ == "oid")?.Val;
        // Only app-only tokens can be allow-listed: a token with a scope is a user, and users need Quotes.Read.
        var isAppOnly = !claims.Any(c => ScopeClaimTypes.Contains(c.Typ));
        if (oid is not null && isAppOnly && allowedCallerObjectIds?.Contains(oid) == true)
            return AuthorizationResult.Allow("allow-listed caller");

        // Claim TYPES only, never values (no object IDs, app IDs or names), so the reason is safe to log.
        // The types plus app-only yes/no are enough to tell "role missing from the token" from "wrong caller".
        var types = string.Join(", ", claims.Select(c => c.Typ).Distinct());
        return AuthorizationResult.Deny($"Caller has neither app role {AppRole} nor scope {DelegatedScope}. App-only token: {(isAppOnly ? "yes" : "no")}. Claim types: {types}.");
    }

    private sealed record ClientPrincipal(string? Auth_Typ, string? Name_Typ, string? Role_Typ, List<PrincipalClaim>? Claims);

    private sealed record PrincipalClaim(string Typ, string Val);
}

public static class AllowList
{
    /// <summary>Parses "id1,id2" (the app setting) into a case-insensitive set. Empty or missing = nobody.</summary>
    public static IReadOnlySet<string> Parse(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}

public sealed record AuthorizationResult(bool IsAllowed, string Reason)
{
    public static AuthorizationResult Allow(string reason) => new(true, reason);
    public static AuthorizationResult Deny(string reason) => new(false, reason);
}
