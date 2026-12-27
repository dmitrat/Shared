using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The way into an application that is already open, on the application's side: it listens on a named pipe only the same
    /// user of the computer can open, and serves everyone who comes with the server given, so an agent outside works with what
    /// the window has open. No port is opened. The other side is an <see cref="IntelligenceMcpBridge"/>, a short process the
    /// agent starts. Of several windows of one program the first is the one agents reach; when it closes, another takes over.
    /// </summary>
    public sealed class IntelligenceMcpListener
    {
        #region Fields

        private readonly IntelligenceMcpServer m_server;

        private readonly string m_name;

        private readonly ILoggerFactory m_loggers;

        private readonly ILogger m_logger;

        private volatile bool m_isListening;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the listener.
        /// </summary>
        /// <param name="server">Serves the clients.</param>
        /// <param name="program">The program, as the bridge names it too; a program with several profiles names the profile as well.</param>
        /// <param name="loggers">Where it logs; null for nowhere.</param>
        public IntelligenceMcpListener(IntelligenceMcpServer server, string program, ILoggerFactory? loggers = null)
        {
            m_server = server ?? throw new ArgumentNullException(nameof(server));
            ArgumentException.ThrowIfNullOrWhiteSpace(program);
            m_name = IntelligenceMcpPipe.NameOf(program);
            m_loggers = loggers ?? NullLoggerFactory.Instance;
            m_logger = m_loggers.CreateLogger<IntelligenceMcpListener>();
        }

        #endregion

        #region Functions

        /// <summary>
        /// Listens until the token is cancelled, and lets every client go then.
        /// </summary>
        /// <param name="cancellationToken">Ends the listening.</param>
        /// <returns>A task that ends, without an exception, once the last client is let go.</returns>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var clients = new List<Task>();
            NamedPipeServerStream? door = null;
            try
            {
                while (true)
                {
                    door ??= await OpenAsync(cancellationToken).ConfigureAwait(false);
                    m_isListening = true;
                    var isCome = await ComesAsync(door, cancellationToken).ConfigureAwait(false);

                    // The next door is opened before this one is given away: the name is never free for another window.
                    var (come, next) = (door, TryCreate(isFirst: false));
                    door = next;
                    m_isListening = next is not null;
                    if (!isCome)
                    {
                        await come.DisposeAsync().ConfigureAwait(false);
                        continue;
                    }

                    clients.RemoveAll(client => client.IsCompleted);
                    clients.Add(ServeAsync(come, cancellationToken));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The application lets no one in any more.
            }
            finally
            {
                m_isListening = false;
                if (door is not null)
                    await door.DisposeAsync().ConfigureAwait(false);

                await Task.WhenAll(clients).ConfigureAwait(false);
            }
        }

        #endregion

        #region Tools

        // The first door, once no other window of the program holds the name.
        private async Task<NamedPipeServerStream> OpenAsync(CancellationToken cancellationToken)
        {
            for (var isTold = false; ; isTold = true)
            {
                if (TryCreate(isFirst: true) is { } door)
                    return door;

                // On Linux and macOS a program that broke down leaves the pipe's file behind, with no one there.
                if (!OperatingSystem.IsWindows() && !await IsAnsweredAsync(cancellationToken).ConfigureAwait(false) && TryCreate(isFirst: false) is { } taken)
                    return taken;

                if (!isTold)
                    m_logger.LogInformation("agents reach another window of the program; this one takes over when that closes");

                await Task.Delay(Retry, cancellationToken).ConfigureAwait(false);
            }
        }

        private NamedPipeServerStream? TryCreate(bool isFirst)
        {
            try
            {
                return new NamedPipeServerStream(m_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    IntelligenceMcpPipe.OPTIONS | (isFirst ? PipeOptions.FirstPipeInstance : PipeOptions.None));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SocketException)
            {
                m_logger.LogDebug(exception, "the pipe {Pipe} could not be opened", m_name);
                return null;
            }
        }

        private async Task<bool> IsAnsweredAsync(CancellationToken cancellationToken)
        {
            try
            {
                await using var probe = new NamedPipeClientStream(".", m_name, PipeDirection.InOut, IntelligenceMcpPipe.OPTIONS);
                await probe.ConnectAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SocketException)
            {
                return true;
            }
        }

        // False for a client that came and was gone before it was let in.
        private static async Task<bool> ComesAsync(NamedPipeServerStream door, CancellationToken cancellationToken)
        {
            try
            {
                await door.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            await Task.Yield();
            try
            {
                await using (pipe)
                await using (var transport = new StreamServerTransport(pipe, pipe, m_name, m_loggers))
                    await m_server.RunAsync(transport, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                m_logger.LogWarning(exception, "the session of an agent outside broke off");
            }
        }

        #endregion

        #region Properties

        /// <summary>Whether agents reach this window: false before it listens and while another window of the program does.</summary>
        public bool IsListening => m_isListening;

        /// <summary>How often a window that another one stands before looks whether that is gone.</summary>
        public TimeSpan Retry { get; init; } = TimeSpan.FromSeconds(5);

        #endregion
    }
}
