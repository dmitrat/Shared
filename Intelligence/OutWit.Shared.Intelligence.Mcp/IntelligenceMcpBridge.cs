using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// The way into an application that is already open, on the agent's side: what the short process an agent starts
    /// (<c>reports mcp</c>) does. It carries what the agent sends over the standard input to the program's
    /// <see cref="IntelligenceMcpListener"/> and the answers back to the standard output, and heeds none of it. Nothing else may
    /// write to the standard output of that process.
    /// </summary>
    public sealed class IntelligenceMcpBridge
    {
        #region Constants

        private const int BUFFER = 64 * 1024;

        // On a line of its own, whether or not the agent ended its last one.
        internal static readonly byte[] LAST_WORD = Encoding.UTF8.GetBytes($"\n{{\"jsonrpc\":\"2.0\",\"method\":\"{IntelligenceMcpTransport.LAST_WORD}\"}}\n");

        #endregion

        #region Fields

        private readonly string m_name;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the bridge.
        /// </summary>
        /// <param name="program">The program, as the listener names it.</param>
        public IntelligenceMcpBridge(string program)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(program);
            m_name = IntelligenceMcpPipe.NameOf(program);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Carries the process's standard input and output until one side leaves.
        /// </summary>
        /// <param name="cancellationToken">Ends it.</param>
        /// <returns>How it ended.</returns>
        public async Task<IntelligenceMcpBridgeEnding> RunAsync(CancellationToken cancellationToken)
        {
            await using var input = Console.OpenStandardInput();
            await using var output = Console.OpenStandardOutput();
            return await RunAsync(input, output, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Carries two streams until one side leaves. Nothing is read from the agent before the program answers, so a host may
        /// serve the agent itself when it is not running. With an <see cref="Absence"/> it ends when the agent leaves, and not
        /// before.
        /// </summary>
        /// <param name="input">What the agent sends.</param>
        /// <param name="output">What the agent reads.</param>
        /// <param name="cancellationToken">Ends it.</param>
        /// <returns>How it ended.</returns>
        public async Task<IntelligenceMcpBridgeEnding> RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(output);

            if (Absence is not null)
            {
                await new IntelligenceMcpBridgeWaiting(m_name, Absence, Wait, Retry, input, output).RunAsync(cancellationToken).ConfigureAwait(false);
                return IntelligenceMcpBridgeEnding.AgentLeft;
            }

            await using var pipe = new NamedPipeClientStream(".", m_name, PipeDirection.InOut, IntelligenceMcpPipe.OPTIONS);
            try
            {
                await pipe.ConnectAsync(Wait, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return IntelligenceMcpBridgeEnding.NotRunning;
            }
            catch (UnauthorizedAccessException)
            {
                return IntelligenceMcpBridgeEnding.NotAllowed;
            }

            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var said = new TaskCompletionSource();
            _ = SendAsync(input, pipe, said, over.Token);
            var isRead = await ReceiveAsync(pipe, output, cancellationToken).ConfigureAwait(false);
            var isSaid = said.Task.IsCompleted;

            // A read of the console cannot be taken back: it is left to the process's end.
            await over.CancelAsync().ConfigureAwait(false);
            return isSaid || !isRead ? IntelligenceMcpBridgeEnding.AgentLeft : IntelligenceMcpBridgeEnding.ProgramLeft;
        }

        #endregion

        #region Tools

        // Ends with the agent's input, which the program is told of: the answers on their way still come. That the agent said all
        // is noted before the program hears it, for it may close at that word; a sending that broke off is no agent that left.
        private static async Task SendAsync(Stream input, NamedPipeClientStream pipe, TaskCompletionSource said, CancellationToken cancellationToken)
        {
            try
            {
                await input.CopyToAsync(pipe, BUFFER, cancellationToken).ConfigureAwait(false);
                said.TrySetResult();
                await pipe.WriteAsync(LAST_WORD, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The program is gone, which the other direction meets as well.
            }
        }

        // False when the agent reads no more.
        private static async Task<bool> ReceiveAsync(NamedPipeClientStream pipe, Stream output, CancellationToken cancellationToken)
        {
            var buffer = new byte[BUFFER];
            while (true)
            {
                int count;
                try
                {
                    count = await pipe.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    return true;
                }

                if (count == 0)
                    return true;

                try
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    return false;
                }
            }
        }

        #endregion

        #region Properties

        /// <summary>How long the program is waited for: until the bridge gives up, or with an <see cref="Absence"/> until it answers the agent itself.</summary>
        public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(3);

        /// <summary>
        /// What the bridge says while the program is not open. With it the bridge stays for as long as the agent does: the
        /// agent finds no tools and is answered in these words, and is told of the tools when the program comes, or comes back.
        /// Null for a bridge that ends when the program is not there or leaves.
        /// </summary>
        public IntelligenceMcpAbsence? Absence { get; init; }

        /// <summary>How often a bridge with an <see cref="Absence"/> looks for the program while it is not there.</summary>
        public TimeSpan Retry { get; init; } = TimeSpan.FromSeconds(2);

        #endregion
    }
}
