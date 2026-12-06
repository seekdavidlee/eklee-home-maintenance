using System.Net;
using System.Net.Mail;

namespace Eklee.HomeMaintenance.Services;

public interface IReminderMailer
{
    Task SendAsync(string server, string username, string secret, string sender, string recipient, string html, int port, CancellationToken cancellationToken);
}

public sealed class ReminderMailer : IReminderMailer
{
    public async Task SendAsync(string server, string username, string secret, string sender, string recipient, string html, int port, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var client = new SmtpClient(server, port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(username, secret)
        };
        using var message = new MailMessage(sender, recipient, "Home maintenance reminder", html) { IsBodyHtml = true };
        await client.SendMailAsync(message, timeout.Token);
    }
}