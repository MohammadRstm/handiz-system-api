using System.Net;
using System.Net.Sockets;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Email.Abstraction;
using ID_Indetails.api.Services.Email.Implementation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.UnitTests.Services;

/// <summary>
/// What a failed email can honestly be called: refused, or sent with no answer. A mail server on this machine plays each
/// part; nothing leaves it.
/// </summary>
public class SmtpEmailSenderTests
{
    /// <summary>Where the server drops the connection, or what it refuses.</summary>
    public enum Ending { TakesIt, DropsAfterTakingIt, DropsBeforeAnswering, RefusesTheAddress }

    private static async Task<(Exception? Failure, bool Received)> SendAsync(Ending ending)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = ServeAsync(listener, ending);
        var sender = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, FromAddress = "no-reply@test.local", FromName = "Test",
        }), NullLogger<SmtpEmailSender>.Instance);
        var failure = await Record.ExceptionAsync(() => sender.SendAsync(new EmailMessage("client@test.local", "Client", "Hello", "<p>Hello</p>", "Hello")));
        return (failure, await serving);
    }

    /// <summary>Speaks just enough SMTP to take one message. True once it has the whole of it.</summary>
    private static async Task<bool> ServeAsync(TcpListener listener, Ending ending)
    {
        using var connection = await listener.AcceptTcpClientAsync();
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream);
        await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("RCPT", StringComparison.Ordinal) && ending == Ending.RefusesTheAddress)
            {
                await writer.WriteLineAsync("550 No such person here");
            }
            else if (line == "DATA")
            {
                await writer.WriteLineAsync("354 Go on");
                while (await reader.ReadLineAsync() is { } body && body != ".")
                {
                }

                if (ending == Ending.DropsBeforeAnswering)
                {
                    return true;
                }

                await writer.WriteLineAsync("250 Taken");
                if (ending == Ending.DropsAfterTakingIt)
                {
                    return true;
                }
            }
            else if (line == "QUIT")
            {
                await writer.WriteLineAsync("221 Bye");
                return ending != Ending.RefusesTheAddress;
            }
            else
            {
                await writer.WriteLineAsync("250 OK");
            }
        }

        return false;
    }

    [Fact]
    public async Task A_message_the_server_took_is_sent_even_when_the_goodbye_fails()
    {
        (await SendAsync(Ending.TakesIt)).ShouldBe((null, true));
        (await SendAsync(Ending.DropsAfterTakingIt)).ShouldBe((null, true));
    }

    [Fact]
    public async Task A_message_with_no_answer_may_have_gone_out_and_a_refused_one_has_not()
    {
        var (unanswered, received) = await SendAsync(Ending.DropsBeforeAnswering);
        received.ShouldBeTrue();
        OutcomeUnknownException.Caused(unanswered).ShouldBeTrue();

        var (refused, _) = await SendAsync(Ending.RefusesTheAddress);
        refused.ShouldNotBeNull();
        OutcomeUnknownException.Caused(refused).ShouldBeFalse();
    }
}
