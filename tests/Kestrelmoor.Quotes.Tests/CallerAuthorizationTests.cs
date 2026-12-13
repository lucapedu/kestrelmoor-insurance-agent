using System.Text;
using System.Text.Json;
using Kestrelmoor.Quotes;

namespace Kestrelmoor.Quotes.Tests;

public class CallerAuthorizationTests
{
    // Builds the X-MS-CLIENT-PRINCIPAL header the way Easy Auth does: base64 JSON with a claims list.
    private static string Header(params (string Typ, string Val)[] claims) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            auth_typ = "aad",
            name_typ = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name",
            role_typ = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
            claims = claims.Select(c => new { typ = c.Typ, val = c.Val }),
        })));

    [Fact]
    public void Agent_with_app_role_is_allowed()
    {
        var result = CallerAuthorization.Check(Header(("roles", "Quotes.Invoke"), ("azp", "some-app")));
        Assert.True(result.IsAllowed);
    }

    [Fact]
    public void App_role_mapped_to_the_long_role_claim_type_is_allowed()
    {
        var result = CallerAuthorization.Check(Header(("http://schemas.microsoft.com/ws/2008/06/identity/claims/role", "Quotes.Invoke")));
        Assert.True(result.IsAllowed);
    }

    [Theory]
    [InlineData("scp")]
    [InlineData("http://schemas.microsoft.com/identity/claims/scope")]
    public void User_with_delegated_scope_is_allowed(string scopeClaimType)
    {
        var result = CallerAuthorization.Check(Header((scopeClaimType, "openid Quotes.Read")));
        Assert.True(result.IsAllowed);
    }

    [Fact]
    public void Valid_token_without_role_or_scope_is_forbidden()
    {
        // The gap Easy Auth alone leaves open: any managed identity in the tenant can get a token for the API.
        var result = CallerAuthorization.Check(Header(
            ("aud", "api://quotes"), ("azp", "any-app-in-tenant"), ("oid", "11111111-2222-3333-4444-555555555555"), ("name", "Jane Customer")));
        Assert.False(result.IsAllowed);
        Assert.Contains("aud", result.Reason);                                   // claim types are logged for diagnosis...
        Assert.Contains("App-only token: yes", result.Reason);
        Assert.DoesNotContain("any-app-in-tenant", result.Reason);               // ...but no claim values:
        Assert.DoesNotContain("11111111-2222-3333-4444-555555555555", result.Reason); // no object IDs,
        Assert.DoesNotContain("Jane Customer", result.Reason);                   // no names
    }

    [Fact]
    public void Similar_names_do_not_count()
    {
        Assert.False(CallerAuthorization.Check(Header(("roles", "Quotes.InvokeAll"))).IsAllowed);
        Assert.False(CallerAuthorization.Check(Header(("scp", "Quotes.ReadWrite"))).IsAllowed);
        Assert.False(CallerAuthorization.Check(Header(("name", "Quotes.Invoke"))).IsAllowed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!!")]
    [InlineData("bm90IGpzb24=")] // base64 of "not json"
    public void Missing_or_malformed_header_is_forbidden(string? header)
    {
        Assert.False(CallerAuthorization.Check(header).IsAllowed);
    }

    private const string ProjectIdentity = "11111111-2222-3333-4444-555555555555";
    private const string OidType = "http://schemas.microsoft.com/identity/claims/objectidentifier";

    [Fact]
    public void Allow_listed_app_without_role_is_allowed()
    {
        // The cached-token case: the identity is right, the role is assigned, but the token predates it.
        var result = CallerAuthorization.Check(Header((OidType, ProjectIdentity), ("azp", "app")), AllowList.Parse($" {ProjectIdentity.ToUpperInvariant()} ,other"));
        Assert.True(result.IsAllowed);
        Assert.Equal("allow-listed caller", result.Reason);
    }

    [Fact]
    public void App_not_on_the_list_is_still_forbidden()
    {
        var result = CallerAuthorization.Check(Header((OidType, "99999999-0000-0000-0000-000000000000")), AllowList.Parse(ProjectIdentity));
        Assert.False(result.IsAllowed);
    }

    [Fact]
    public void User_token_cannot_use_the_allow_list()
    {
        // A user's token carries a scope; users must have Quotes.Read, even if their oid were listed.
        var result = CallerAuthorization.Check(Header((OidType, ProjectIdentity), ("scp", "User.Read")), AllowList.Parse(ProjectIdentity));
        Assert.False(result.IsAllowed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void Empty_allow_list_allows_nobody(string? setting)
    {
        Assert.Empty(AllowList.Parse(setting));
        Assert.False(CallerAuthorization.Check(Header((OidType, ProjectIdentity)), AllowList.Parse(setting)).IsAllowed);
    }
}
