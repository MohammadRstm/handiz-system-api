using System.Net.Sockets;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Email.Abstraction;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ID_Indetails.api.Services.Email.Implementation;

/// <summary>Sends email over SMTP (Mailpit locally, a real mail server in production).</summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
        mime.To.Add(new MailboxAddress(message.ToName ?? string.Empty, message.ToAddress));
        if (message.ReplyToAddress is not null)
        {
            mime.ReplyTo.Add(new MailboxAddress(message.ReplyToName ?? string.Empty, message.ReplyToAddress));
        }

        mime.Subject = message.Subject;
        var body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody };
        foreach (var image in message.InlineImages ?? [])
        {
            var resource = body.LinkedResources.Add(image.ContentId, image.Content, ContentType.Parse(image.MimeType));
            resource.ContentId = image.ContentId;
        }

        foreach (var attachment in message.Attachments ?? [])
        {
            body.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.MimeType));
        }

        mime.Body = body.ToMessageBody();

        // a slow mail server mustn't hold a request (or the rows it locked) for MailKit's default two minutes
        using var client = new SmtpClient { Timeout = (int)TimeSpan.FromSeconds(15).TotalMilliseconds };
        await client.ConnectAsync(
            _options.Host,
            _options.Port,
            _options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
            cancellationToken);

        if (!string.IsNullOrEmpty(_options.Username))
        {
            await client.AuthenticateAsync(_options.Username, _options.Password ?? string.Empty, cancellationToken);
        }

        try
        {
            await client.SendAsync(mime, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or SocketException or TimeoutException or OperationCanceledException or ProtocolException)
        {
            // the server never answered, which it may have done after taking the message: a refusal is another exception
            throw new OutcomeUnknownException("The mail server stopped answering while the message was being sent.", exception);
        }

        try
        {
            await client.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // the server has taken the message: a goodbye that fails doesn't undo that
            logger.LogInformation("The mail server closed the connection badly after taking a message: {Reason}.", exception.GetType().Name);
        }
    }
}
