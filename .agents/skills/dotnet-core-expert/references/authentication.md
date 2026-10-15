# Authentication and authorization: secure defaults

**Do not introduce a login system just because this reference exists.** First identify: whether authentication is actually required, existing identity provider/claims, public/private client types, browser/desktop/API boundaries and permitted authorization model. Ask for a security-significant missing decision rather than inventing credentials, token issuers or access rules.

## Choose the right approach

| Situation | Default direction |
| --- | --- |
| Existing corporate/hosted OIDC identity | Use established OpenID Connect provider and validate API access tokens |
| WinForms desktop authenticates a user | Treat WinForms as a **public client**; use system browser + Authorization Code with PKCE when OIDC/OAuth is needed. Do not embed a `client_secret` in an executable. |
| ASP.NET Core application owns local user accounts | Prefer ASP.NET Core Identity or an audited identity component rather than ad-hoc hashing/token endpoints |
| Machine-to-machine integration | Use source-appropriate credentials and least privilege with a proper issuer or managed identity where possible |
| Public read-only endpoint | Authentication may not be necessary; apply rate limiting/abuse controls if needed |

Avoid recommending OAuth/OIDC where an existing approved project requirement specifies a different suitable protocol. Authentication does not replace authorization.

## API bearer-token validation with an external issuer

**Only** if the project already has (or explicitly selects) an OIDC issuer and audience. Requires matching `Microsoft.AspNetCore.Authentication.JwtBearer` package and configuration; the settings below are deliberate **names**, not known project values.

```csharp
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var authority = builder.Configuration["Authentication:Authority"]
    ?? throw new InvalidOperationException("Authentication authority is missing.");
var audience = builder.Configuration["Authentication:Audience"]
    ?? throw new InvalidOperationException("Authentication audience is missing.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = authority; // Trusted HTTPS OIDC discovery endpoint.
        options.Audience = audience;
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true
        };
    });

builder.Services.AddAuthorization();

// After builder.Build(), before mapping protected endpoints:
app.UseAuthentication();
app.UseAuthorization();
```

The snippet combines *service registration* (before `builder.Build`) and *middleware* (after build) for clarity. Do not paste into one scope without adjusting. HTTPS, token signing keys, issuer, audience and lifetime need to be verified. For APIs, validate **access** tokens, not arbitrary ID tokens. If `MapInboundClaims = false`, read the subject as `principal.FindFirst("sub")?.Value` rather than assuming a mapped `ClaimTypes.NameIdentifier` exists.

Example endpoint policy (adapt to the project's access model):

```csharp
app.MapGet("/api/account/me", (ClaimsPrincipal user) =>
{
    var subject = user.FindFirst("sub")?.Value;
    return subject is null ? Results.Unauthorized() : Results.Ok(new { Subject = subject });
})
.RequireAuthorization();
```

This requires `using System.Security.Claims;`. Check scopes/permissions and tenant boundaries for every protected resource, not merely whether a token is valid.

## Passwords and local identity

- Prefer the project-approved identity component, such as `ASP.NET Core Identity` with `IPasswordHasher<TUser>`. It handles salt/format/versioning/rehash behavior; use its verification result including `SuccessRehashNeeded` correctly.
- **Never** copy the original custom PBKDF2 verification loop. It compared bytes with early return and lacked hash-format/version/iteration upgrade handling. Avoid custom password storage formats without a specific audited requirement.
- OWASP recommends a memory-hard modern password hash (e.g., Argon2id) for new designs, where platform/identity requirements allow; for PBKDF2-HMAC-SHA256, its current guidance is at least 600,000 iterations. Built-in Identity settings and migrations are independent choices; do not claim they automatically implement an external OWASP profile.
- If custom cryptographic byte comparisons are ever legitimately required, use `CryptographicOperations.FixedTimeEquals` where appropriate, not a first-mismatch loop. This is **not** permission to implement your own password hasher.

## Security checklist

- Validate issuer, signature, audience, lifetime, algorithm and scopes/permissions under the project's identity model. Reject invalid/expired/revoked tokens according to the chosen provider's capabilities.
- Use per-resource authorization, not just `[Authorize]`/`RequireAuthorization` globally. Never accept `UserId` from request body as an authorization shortcut.
- Store secrets in development user-secrets or ignored local configuration; use a real secret manager/injected secret files for deployed environments. Do not print auth headers, cookies, refresh tokens or passwords.
- Protect interactive sign-in from brute force (rate limiting, lockout, MFA when warranted). Avoid account enumeration in public errors.
- Choose appropriate cookie CSRF protections when using cookie sessions. Don't assume JWT is necessary for every WinForms/API pair.
- For shared Google Drive export, authorize the service/account and scopes appropriately; don't push privileged OAuth secrets into distributed WinForms installations.
- Test: missing token, bad signature, wrong audience/issuer, expiration, missing permission, wrong user's object, logout/refresh behavior relevant to the chosen identity model.

Docs: https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication · https://learn.microsoft.com/aspnet/core/security/authentication/identity-configuration · https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html
