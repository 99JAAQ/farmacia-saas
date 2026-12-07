using Farmacia.Application.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Farmacia.Infrastructure.Identity;

/// <summary>Creates the short-lived JWT the client sends on every request.</summary>
internal sealed class AccessTokenIssuer(IOptions<JwtOptions> options, TimeProvider time)
{
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, DateTimeOffset ExpiresAt) Issue(ApplicationUser user, IReadOnlyList<string> roles)
    {
        var jwt = options.Value;
        var now = time.GetUtcNow();
        var expiresAt = now.AddMinutes(jwt.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email!,
                [JwtRegisteredClaimNames.Name] = user.FullName,
                [ClaimNames.Role] = roles.ToArray(),
            },
        };

        // The platform administrator has no pharmacy: without the claim, no business endpoint lets it in.
        if (user.PharmacyId is { } pharmacyId)
            descriptor.Claims[ClaimNames.PharmacyId] = pharmacyId.ToString();

        // With a temporary password, the policies only let the user change it (Policies.Configure).
        if (user.MustChangePassword)
            descriptor.Claims[ClaimNames.MustChangePassword] = "true";

        // The public demo: the policies keep its shared users away from passwords, users and the pharmacy's details.
        if (Demo.DemoAccounts.IsDemo(user.Email))
            descriptor.Claims[ClaimNames.Demo] = "true";

        return (_handler.CreateToken(descriptor), expiresAt);
    }
}
