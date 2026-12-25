
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Localization;
using Microsoft.Extensions.Options;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;

namespace Agents.WebAPI.Security;

public class LocalOperatorAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "LocalOperator";
    public const string PolicyName = "AuthenticatedLocalOperator";
    public const string OperatorSubject = "local-human-operator";

    public const string CredentialDigestConfigurationKey = "Security:LocalOperator:CredentialSha256";

    private readonly IConfiguration _configuration;

    public LocalOperatorAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
                                              ILoggerFactory logger,
                                              UrlEncoder encoder,
                                              IConfiguration configuration) :base(options, logger,encoder)
    {
        _configuration = configuration;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.IsHttps)
        {
            return Reject();
        }

        var configureDigest = _configuration[CredentialDigestConfigurationKey];

        if (!TryDecodeHex(configureDigest, out var expectedDigest))
        {
            return Reject();
        }

        var authorization = Request.Headers["Authorization"];

        if (authorization.Count == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (authorization.Count != 1)
        {
            return Reject();
        }

        var header = authorization[0];

        const string prefix = "Bearer ";

        if (header is null ||
            !header.StartsWith(
        prefix,
        StringComparison.OrdinalIgnoreCase))
        {
            return Reject();
        }

        var credential = header[prefix.Length..];

        if (!TryDecodeHex(credential,
            out var credentialBytes))
        {
            return Reject();
        }

        var actualDigest = SHA256.HashData(credentialBytes);

        if (!CryptographicOperations.FixedTimeEquals(actualDigest,
            expectedDigest))
        {
            return Reject();
        }

        var identity = new ClaimsIdentity([
            new Claim(
                ClaimTypes.NameIdentifier,
                OperatorSubject)
            ], Scheme.Name);

        var principle = new ClaimsPrincipal(identity);

        var ticket = new AuthenticationTicket(principle,
            Scheme.Name);

        return Task.FromResult(AuthenticateResult.Success(ticket));

    }

    protected override Task HandleChallengeAsync(
    AuthenticationProperties properties)
    {
        RecordAuthenticationDenial(
            "AuthenticationRequired");

        return base.HandleChallengeAsync(properties);
    }

    protected override Task HandleForbiddenAsync(
        AuthenticationProperties properties)
    {
        RecordAuthenticationDenial(
            "OperatorAuthorizationDenied");

        return base.HandleForbiddenAsync(properties);
    }

    private void RecordAuthenticationDenial(
        string reason)
    {
        var journal =
            Context.RequestServices
                .GetRequiredService<IToolAuditJournal>();

        var clock =
            Context.RequestServices
                .GetRequiredService<TimeProvider>();

        journal.Append(
            new ToolAuditEntry(
                InvocationId: Guid.NewGuid(),

                OccurredAtUtc: clock.GetUtcNow(),

                OrganizationId: null,

                EmployeeId: null,

                AgentKey: null,

                ExecutionId: null,

                AssignmentId: null,

                ToolName: "LocalOperatorAuthentication",

                ResourceId: null,

                Outcome: ToolAuditOutcome.Denied,

                Reason: reason,

                PolicyVersion:
                    ToolAuditEvidenceIntegrity.IntegrityVersion));
    }
    private bool TryDecodeHex(string? value, out byte[] bytes)
    {
        bytes = [];

        if (value is null || value.Length != 64)
        {
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(value);

            return bytes.Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static Task<AuthenticateResult> Reject()
    {
        return Task.FromResult(
            AuthenticateResult.Fail(
                "Local operator authentication failed."));
    }
}
