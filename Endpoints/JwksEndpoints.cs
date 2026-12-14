using Microsoft.IdentityModel.Tokens;
using tms_backend.Auth;

namespace tms_backend.Endpoints;

/// <summary>
/// OIDC-style JWKS endpoint exposing the RSA public key for JWT verification. Remote
/// stations (emulation-station) fetch this to validate tokens without holding any secret —
/// the private key never leaves this machine. Standard path so generic OIDC clients can
/// discover it automatically.
/// </summary>
public static class JwksEndpoints
{
    /// <summary>Maps the anonymous <c>GET /.well-known/jwks.json</c> endpoint.</summary>
    public static IEndpointRouteBuilder MapJwksEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/jwks.json", GetJwks).AllowAnonymous();
        return app;
    }

    private static IResult GetJwks(RsaKeyProvider keyProvider)
    {
        var parameters = keyProvider.PublicKey.ExportParameters(false);

        return Results.Json(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    kid = keyProvider.KeyId,
                    alg = SecurityAlgorithms.RsaSha256,
                    n = Base64UrlEncoder.Encode(parameters.Modulus),
                    e = Base64UrlEncoder.Encode(parameters.Exponent),
                }
            }
        });
    }
}
