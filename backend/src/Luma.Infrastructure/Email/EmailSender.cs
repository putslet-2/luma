using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Email;

public sealed record EmailMessage(string To, string Subject, string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public sealed class EmailOptions
{
    /// <summary>"File" (development: emails are written to <see cref="OutboxPath"/>), "Smtp", or "None".</summary>
    public string Mode { get; set; } = "None";

    public string OutboxPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".luma", "outbox");
    public string From { get; set; } = "Luma <no-reply@luma.local>";

    /// <summary>Where the app runs; reset links point here (e.g. https://app.example.com).</summary>
    public string AppUrl { get; set; } = "http://127.0.0.1:8081";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool SmtpEnableSsl { get; set; } = true;
    public string? SmtpUser { get; set; }

    /// <summary>Set with user-secrets or the production secret store, never in appsettings.</summary>
    public string? SmtpPassword { get; set; }
}

/// <summary>
/// Development only: writes each email to a file in the outbox folder (outside the repository) instead of sending it.
/// Files are readable only by the current user because they can contain one-time links.
/// </summary>
public sealed class FileEmailSender(IOptions<EmailOptions> options, TimeProvider clock) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        var o = options.Value;
        Directory.CreateDirectory(o.OutboxPath);
        var now = clock.GetUtcNow();
        var name = $"{now:yyyyMMdd-HHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.eml";
        var path = Path.Combine(o.OutboxPath, name);
        var text = new StringBuilder()
            .Append("From: ").AppendLine(o.From)
            .Append("To: ").AppendLine(m.To)
            .Append("Subject: ").AppendLine(m.Subject)
            .Append("Date: ").AppendLine(now.ToString("r", CultureInfo.InvariantCulture))
            .AppendLine("Content-Type: text/plain; charset=utf-8")
            .AppendLine()
            .AppendLine(m.Body)
            .ToString();
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        var o = options.Value;
        using var client = new SmtpClient(o.SmtpHost, o.SmtpPort) { EnableSsl = o.SmtpEnableSsl };
        if (!string.IsNullOrEmpty(o.SmtpUser)) client.Credentials = new NetworkCredential(o.SmtpUser, o.SmtpPassword);
        using var mail = new MailMessage { From = new MailAddress(o.From), Subject = m.Subject, Body = m.Body, BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 };
        mail.To.Add(m.To);
        await client.SendMailAsync(mail, ct);
    }
}

/// <summary>Used when no email delivery is configured: nothing is sent, and the problem is logged.</summary>
public sealed class DisabledEmailSender(ILogger<DisabledEmailSender> log) : IEmailSender
{
    public Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        log.LogError("Email delivery is not configured (Email:Mode). An email with subject '{Subject}' was not sent.", m.Subject);
        return Task.CompletedTask;
    }
}
