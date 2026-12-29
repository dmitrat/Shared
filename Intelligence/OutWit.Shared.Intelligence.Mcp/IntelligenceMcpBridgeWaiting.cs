using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using OutWit.Shared.Intelligence.Mcp.Model;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// One agent's stay at a bridge that does not leave when the program does. While the program is open it answers; while it
    /// is not, an <see cref="IntelligenceMcpStandIn"/> does. The stand-in hears the greeting and the subscriptions of the agent
    /// in either case, so it can take over at any moment and tell of the change. A request is answered once, by the one it was
    /// put to: what the other says of it is dropped.
    /// </summary>
    internal sealed class IntelligenceMcpBridgeWaiting
    {
        #region Constants

        private static readonly RequestId GREETING = new("outwit-bridge-greeting");

        /// <summary>One look at the door: the program is there or it is not.</summary>
        private static readonly TimeSpan LOOK = TimeSpan.FromMilliseconds(20);

        /// <summary>A program that does not greet back in this time is taken for one that is not there.</summary>
        private static readonly TimeSpan GREETING_TIME = TimeSpan.FromSeconds(10);

        /// <summary>The stand-in answers at once; no longer than this is waited for it.</summary>
        private static readonly TimeSpan DRAIN = TimeSpan.FromSeconds(2);

        #endregion

        #region Fields

        private readonly string m_name;

        private readonly TimeSpan m_wait;

        private readonly TimeSpan m_retry;

        private readonly Stream m_input;

        private readonly Stream m_output;

        private readonly IntelligenceMcpStandIn m_standIn;

        /// <summary>Held for a message of the agent, for the program's coming and for its leaving: one of them at a time.</summary>
        private readonly SemaphoreSlim m_turn = new(1, 1);

        private readonly SemaphoreSlim m_writing = new(1, 1);

        private readonly IntelligenceMcpAsked m_asked = new();

        private readonly TaskCompletionSource m_looked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource m_deaf = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private NamedPipeClientStream? m_program;

        private volatile bool m_isAgentGone;

        private int m_saying;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates the stay.
        /// </summary>
        /// <param name="name">The program's pipe.</param>
        /// <param name="absence">What the agent is told while the program is not there.</param>
        /// <param name="wait">How long the program is waited for before the agent is heard.</param>
        /// <param name="retry">How often it is looked for afterwards.</param>
        /// <param name="input">What the agent sends.</param>
        /// <param name="output">What the agent reads.</param>
        public IntelligenceMcpBridgeWaiting(string name, IntelligenceMcpAbsence absence, TimeSpan wait, TimeSpan retry, Stream input, Stream output)
        {
            m_name = name;
            m_wait = wait;
            m_retry = retry;
            m_input = input;
            m_output = output;
            m_standIn = new IntelligenceMcpStandIn(absence, SayAsync);
        }

        #endregion

        #region Functions

        /// <summary>
        /// Carries the agent's words until it leaves and is answered.
        /// </summary>
        /// <param name="cancellationToken">Ends it.</param>
        /// <returns>A task that ends when the agent is gone.</returns>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var standing = m_standIn.RunAsync(over.Token);
            var attending = AttendAsync(over.Token);
            try
            {
                // Who answers is known before the agent is heard: a program that is there greets it itself.
                await Task.WhenAny(m_looked.Task, attending).WaitAsync(cancellationToken).ConfigureAwait(false);

                // A read of the console cannot be taken back: it is left to the process's end.
                await Task.WhenAny(HearAsync(over.Token), m_deaf.Task).WaitAsync(cancellationToken).ConfigureAwait(false);
                if (!m_deaf.Task.IsCompleted)
                    await FarewellAsync(attending, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await over.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(standing, attending).ConfigureAwait(false);
            }
        }

        #endregion

        #region Agent

        private async Task HearAsync(CancellationToken cancellationToken)
        {
            var lines = new IntelligenceMcpLines(m_input);
            try
            {
                while (await lines.ReadAsync(cancellationToken).ConfigureAwait(false) is { } line)
                {
                    await m_turn.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        await PassAsync(line, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        m_turn.Release();
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The agent is gone, or the stay is over.
            }
        }

        private async Task PassAsync(byte[] line, CancellationToken cancellationToken)
        {
            var message = IntelligenceMcpLines.Parse(line);
            var isForBoth = m_asked.Hear(message, line, m_program is not null);
            if (message is not null && (isForBoth || m_program is null))
                m_standIn.Hear(message);

            if (m_program is not null)
                await TrySendAsync(m_program, line, cancellationToken).ConfigureAwait(false);
        }

        // The agent says no more; what it asked for is still answered, by a program for as long as its server allows.
        private async Task FarewellAsync(Task attending, CancellationToken cancellationToken)
        {
            bool isProgramThere;
            await m_turn.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                m_isAgentGone = true;
                isProgramThere = m_program is not null && await TrySendAsync(m_program, IntelligenceMcpBridge.LAST_WORD, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                m_turn.Release();
            }

            if (isProgramThere)
                await Task.WhenAny(attending, m_deaf.Task).WaitAsync(cancellationToken).ConfigureAwait(false);

            await DrainAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task WriteAsync(byte[] line, CancellationToken cancellationToken)
        {
            await m_writing.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await m_output.WriteAsync(line, cancellationToken).ConfigureAwait(false);
                await m_output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                m_deaf.TrySetResult();
            }
            finally
            {
                m_writing.Release();
            }
        }

        #endregion

        #region Program

        // Looks for the program, and stays with it for as long as it is there, until the agent is gone.
        private async Task AttendAsync(CancellationToken cancellationToken)
        {
            var wait = m_wait;
            try
            {
                while (!m_isAgentGone)
                {
                    await using (var pipe = await ConnectAsync(wait, cancellationToken).ConfigureAwait(false))
                    {
                        var lines = pipe is null ? null : new IntelligenceMcpLines(pipe);
                        var isCome = pipe is not null && await ComeAsync(pipe, lines!, cancellationToken).ConfigureAwait(false);
                        m_looked.TrySetResult();
                        if (isCome)
                        {
                            await HearProgramAsync(lines!, cancellationToken).ConfigureAwait(false);
                            await LeaveAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }

                    wait = LOOK;
                    if (!m_isAgentGone)
                        await Task.Delay(m_retry, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The stay is over.
            }
        }

        private async Task<NamedPipeClientStream?> ConnectAsync(TimeSpan wait, CancellationToken cancellationToken)
        {
            var pipe = new NamedPipeClientStream(".", m_name, PipeDirection.InOut, IntelligenceMcpPipe.OPTIONS);
            var isConnected = false;
            try
            {
                await pipe.ConnectAsync(wait, cancellationToken).ConfigureAwait(false);
                m_standIn.IsNotAllowed = false;
                isConnected = true;
                return pipe;
            }
            catch (UnauthorizedAccessException)
            {
                m_standIn.IsNotAllowed = true;
                return null;
            }
            catch (Exception exception) when (exception is TimeoutException or IOException)
            {
                m_standIn.IsNotAllowed = false;
                return null;
            }
            finally
            {
                if (!isConnected)
                    await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }

        // The program takes over: it is told what the agent said of itself, and the agent that there are other tools now.
        private async Task<bool> ComeAsync(NamedPipeClientStream pipe, IntelligenceMcpLines lines, CancellationToken cancellationToken)
        {
            await m_turn.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (m_isAgentGone)
                    return false;

                await DrainAsync(cancellationToken).ConfigureAwait(false);
                if (!await GreetAsync(pipe, lines, cancellationToken).ConfigureAwait(false))
                    return false;

                m_program = pipe;
            }
            finally
            {
                m_turn.Release();
            }

            TellChanged();
            return true;
        }

        private async Task<bool> GreetAsync(NamedPipeClientStream pipe, IntelligenceMcpLines lines, CancellationToken cancellationToken)
        {
            var (greeting, isGreeted, subscriptions) = m_asked.Introduction(GREETING);
            if (greeting is not null)
            {
                if (!await TrySendAsync(pipe, IntelligenceMcpLines.Write(greeting), cancellationToken).ConfigureAwait(false) || !await IsWelcomeAsync(lines, cancellationToken).ConfigureAwait(false))
                    return false;

                if (isGreeted && !await TrySendAsync(pipe, IntelligenceMcpLines.Write(new JsonRpcNotification { Method = NotificationMethods.InitializedNotification }), cancellationToken).ConfigureAwait(false))
                    return false;
            }

            foreach (var line in subscriptions)
                if (!await TrySendAsync(pipe, line, cancellationToken).ConfigureAwait(false))
                    return false;

            return true;
        }

        private static async Task<bool> IsWelcomeAsync(IntelligenceMcpLines lines, CancellationToken cancellationToken)
        {
            using var late = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            late.CancelAfter(GREETING_TIME);
            try
            {
                while (await lines.ReadAsync(late.Token).ConfigureAwait(false) is { } line)
                    if (IntelligenceMcpLines.Parse(line) is JsonRpcMessageWithId answer and not JsonRpcRequest && answer.Id == GREETING)
                        return answer is JsonRpcResponse;

                return false;
            }
            catch (IOException)
            {
                return false;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        private async Task HearProgramAsync(IntelligenceMcpLines lines, CancellationToken cancellationToken)
        {
            try
            {
                while (await lines.ReadAsync(cancellationToken).ConfigureAwait(false) is { } line)
                    if (m_asked.IsPassed(IntelligenceMcpLines.Parse(line), isOfProgram: true))
                        await WriteAsync(line, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The program broke down, which is the same to the agent.
            }
        }

        // The stand-in takes over: what the program did not answer is put to it.
        private async Task LeaveAsync(CancellationToken cancellationToken)
        {
            await m_turn.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                m_program = null;
                var (left, welcome) = m_asked.HandOver();
                foreach (var request in left)
                    if (request.Method == RequestMethods.ToolsCall)
                        m_standIn.HearInterrupted(request);
                    else if (request.Method != RequestMethods.Initialize)
                        m_standIn.Hear(request);
                    else if (welcome is not null)
                        await SayAsync(welcome, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                m_turn.Release();
            }

            if (!m_isAgentGone)
                TellChanged();
        }

        // False when the program is gone, which is met where it is read as well.
        private static async Task<bool> TrySendAsync(NamedPipeClientStream pipe, byte[] line, CancellationToken cancellationToken)
        {
            try
            {
                await pipe.WriteAsync(line, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
                return false;
            }
        }

        #endregion

        #region Stand-in

        private async Task SayAsync(JsonRpcMessage message, CancellationToken cancellationToken)
        {
            // Counted from before the question is struck off until its answer is written: in between the agent is owed it still.
            Interlocked.Increment(ref m_saying);
            try
            {
                if (m_asked.IsPassed(message, isOfProgram: false))
                    await WriteAsync(IntelligenceMcpLines.Write(message), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref m_saying);
            }
        }

        // An agent that has not said yet that it is there is told nothing.
        private void TellChanged()
        {
            if (m_asked.IsThere)
                m_standIn.TellChanged();
        }

        private async Task DrainAsync(CancellationToken cancellationToken)
        {
            for (var watch = Stopwatch.StartNew(); (m_asked.IsStandInAsked || Volatile.Read(ref m_saying) > 0) && watch.Elapsed < DRAIN;)
                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }

        #endregion
    }
}
