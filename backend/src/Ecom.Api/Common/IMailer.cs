namespace Ecom.Api.Common;

public interface IMailer
{
    Task SendAsync(string to, string subject, string body);
}

/// <summary>
/// Placeholder. Replace with an SMTP/provider implementation (see docs/BACKLOG.md).
/// In development it logs the whole message so you can copy invitation tokens.
/// Outside development it never logs the body, because bodies contain secrets such as invitation tokens.
/// </summary>
public sealed class DevMailer : IMailer
{
    private readonly ILogger<DevMailer> _log;
    private readonly bool _isDevelopment;

    public DevMailer(ILogger<DevMailer> log, IHostEnvironment env)
    {
        _log = log;
        _isDevelopment = env.IsDevelopment();
    }

    public Task SendAsync(string to, string subject, string body)
    {
        if (_isDevelopment)
            _log.LogInformation("[DEV MAIL] to={To} subject=\"{Subject}\"\n{Body}", to, subject, body);
        else
            _log.LogWarning("Mail provider not configured; message to {To} (\"{Subject}\") was NOT sent", to, subject);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends real email over SMTP with MailKit (any provider: Gmail app password, Brevo, SendGrid, your own server).
/// Enabled when Mail:Host is set. Settings: Mail:Host, Mail:Port (587), Mail:User, Mail:Password, Mail:From, Mail:UseSsl (true).
/// Port 465 uses an implicit TLS connection; other ports upgrade with STARTTLS.
/// </summary>
public sealed class SmtpMailer : IMailer
{
    private readonly string _host, _from;
    private readonly int _port;
    private readonly string? _user, _password;
    private readonly bool _ssl;

    public SmtpMailer(IConfiguration config)
    {
        _host = config["Mail:Host"] ?? throw new InvalidOperationException("Mail:Host is required for SMTP");
        _port = int.TryParse(config["Mail:Port"], out var p) ? p : 587;
        _user = config["Mail:User"];
        _password = config["Mail:Password"]?.Replace(" ", "");
        _from = config["Mail:From"] ?? _user ?? throw new InvalidOperationException("Mail:From is required for SMTP");
        _ssl = !string.Equals(config["Mail:UseSsl"], "false", StringComparison.OrdinalIgnoreCase);
    }

    public async Task SendAsync(string to, string subject, string body)
    {
        var msg = new MimeKit.MimeMessage();
        msg.From.Add(MimeKit.MailboxAddress.Parse(_from));
        msg.To.Add(MimeKit.MailboxAddress.Parse(to));
        msg.Subject = subject;
        msg.Body = new MimeKit.TextPart("plain") { Text = body };

        using var client = new MailKit.Net.Smtp.SmtpClient { Timeout = 20000 };
        var mode = !_ssl ? MailKit.Security.SecureSocketOptions.None
            : _port == 465 ? MailKit.Security.SecureSocketOptions.SslOnConnect
            : MailKit.Security.SecureSocketOptions.StartTls;
        await client.ConnectAsync(_host, _port, mode);
        if (!string.IsNullOrEmpty(_user)) await client.AuthenticateAsync(_user, _password ?? "");
        await client.SendAsync(msg);
        await client.DisconnectAsync(true);
    }
}
