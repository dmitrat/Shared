using System.Net;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// The service sums up a conversation itself: asked with the conversation's own instructions, tools and messages, it
    /// signs what it wrote, and takes it back in the place of the messages, first of all and unchanged. A model that does
    /// not take it back, or another vendor's, reads it as text.
    /// </summary>
    [TestFixture]
    public sealed class CompactionTests
    {
        #region Constants

        private const string BETA = "compact-2026-09-04";

        private const string BLOCK = """{"type":"compaction","content":"They compare cities.","signature":"sig-c"}""";

        private const string SUMMARY = """
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[{"type":"compaction","content":"They compare cities.","signature":"sig-c"}],
            "stop_reason":"compaction","usage":{"input_tokens":0,"output_tokens":0,"iterations":[{"type":"compaction","input_tokens":144,"cache_read_input_tokens":1000,"output_tokens":276}]}}
            """;

        private const string ANSWER = """{"model":"claude-opus-5-6","stop_reason":"end_turn","content":[{"type":"text","text":"Fine."}],"usage":{"input_tokens":42,"output_tokens":17}}""";

        private const string REFUSAL = """
            {"type":"error","error":{"type":"invalid_request_error","message":"messages.0.content.0: the compaction block is not valid","details":{"error_code":"compaction_signature_invalid"}}}
            """;

        private const string THINKING_REFUSAL = """{"type":"error","error":{"type":"invalid_request_error","message":"The block is bound to a different conversation."}}""";

        private const string THINKING = """[{"at":0,"block":{"type":"thinking","thinking":"","signature":"sig-1"}}]""";

        #endregion

        #region Asking Tests

        [TestCase(null)]
        [TestCase("Keep the cities.")]
        public async Task ASummaryIsAskedForWithTheConversationAsItIsTest(string? instructions)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            await Provider(handler).ConverseAsync(Conversation(ends: true));
            var asked = JsonDocument.Parse(handler.RequestJson).RootElement;
            Assert.That(asked.TryGetProperty("compaction", out _), Is.False);
            Assert.That(handler.Beta, Is.Empty);

            handler.RawResponse = SUMMARY;
            var request = Conversation();
            request.IsCompaction = true;
            request.CompactionInstructions = instructions;
            var response = await Provider(handler).ConverseAsync(request);

            var sent = JsonDocument.Parse(handler.RequestJson).RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(sent.GetProperty("compaction").GetRawText(), Is.EqualTo(instructions is null ? """{"type":"summarize"}""" : """{"type":"summarize","instructions":"Keep the cities."}"""));
                Assert.That(handler.Beta, Is.EqualTo(BETA));
                Assert.That(sent.GetProperty("system").GetRawText(), Is.EqualTo(asked.GetProperty("system").GetRawText()), "the thinking that stays is held to these");
                Assert.That(sent.GetProperty("tools").GetRawText(), Is.EqualTo(asked.GetProperty("tools").GetRawText()));
                Assert.That(sent.GetProperty("output_config").GetRawText(), Is.EqualTo(asked.GetProperty("output_config").GetRawText()));
                Assert.That(sent.GetProperty("messages")[1].GetProperty("content")[0].GetProperty("signature").GetString(), Is.EqualTo("sig-1"));
                Assert.That(sent.GetProperty("messages").GetArrayLength(), Is.EqualTo(2), "it may end with the model's message");

                Assert.That((response.Stop, response.Message.Text), Is.EqualTo((IntelligenceConversationStopKind.Complete, "They compare cities.")));
                Assert.That(response.Message.Continuation, Does.Contain("sig-c"));
                Assert.That((response.Usage!.InputTokens, response.Usage.OutputTokens), Is.EqualTo(((int?)1144, (int?)276)), "what it took is counted apart, and is paid for");
            });
        }

        [Test]
        public async Task AStreamedSummaryComesWholeTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = """
                    event: message_start
                    data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[],"stop_reason":null,"usage":{"input_tokens":0,"output_tokens":0}}}

                    event: ping
                    data: {"type":"ping"}

                    event: content_block_start
                    data: {"type":"content_block_start","index":0,"content_block":BLOCK}

                    event: content_block_stop
                    data: {"type":"content_block_stop","index":0}

                    event: message_delta
                    data: {"type":"message_delta","delta":{"stop_reason":"compaction"},"usage":{"input_tokens":0,"output_tokens":0,"iterations":[{"type":"compaction","input_tokens":144,"output_tokens":276}]}}

                    event: message_stop
                    data: {"type":"message_stop"}


                    """.Replace("BLOCK", BLOCK).ReplaceLineEndings("\n")
            };
            var request = Conversation();
            request.IsCompaction = true;

            IntelligenceConversationResponse? response = null;
            await foreach (var item in Provider(handler).StreamAsync(request))
                response = item.Response ?? response;

            Assert.Multiple(() =>
            {
                Assert.That((response!.Stop, response.Message.Text), Is.EqualTo((IntelligenceConversationStopKind.Complete, "They compare cities.")));
                Assert.That(JsonDocument.Parse(response.Message.Continuation!).RootElement[0].GetProperty("block").GetRawText(), Is.EqualTo(BLOCK));
                Assert.That((response.Usage!.InputTokens, response.Usage.OutputTokens), Is.EqualTo(((int?)144, (int?)276)));
                Assert.That(handler.Beta, Is.EqualTo(BETA));
            });
        }

        [Test]
        public void AModelThatSumsUpNothingIsNotAskedTest()
        {
            var handler = new HttpMessageHandlerFixture();
            var request = Conversation();
            request.IsCompaction = true;

            var error = Assert.ThrowsAsync<IntelligenceCapabilityException>(async () => await Provider(handler, "claude-haiku-4-5").ConverseAsync(request));

            Assert.That((error!.Capability, handler.Calls), Is.EqualTo((IntelligenceCapability.Compaction, 0)));
            Assert.That(Provider(handler, "claude-haiku-4-5").Capabilities.StateOf(IntelligenceCapability.Compaction), Is.EqualTo(IntelligenceCapabilityState.Unsupported));
            Assert.That(Provider(handler).Capabilities.Supports(IntelligenceCapability.Compaction), Is.True);
        }

        #endregion

        #region Giving Back Tests

        [Test]
        public async Task ASummaryGoesBackFirstAsItWasSignedTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };

            await Provider(handler).ConverseAsync(Summed());

            var messages = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("messages");
            var block = messages[0].GetProperty("content")[0];
            Assert.Multiple(() =>
            {
                Assert.That((messages[0].GetProperty("role").GetString(), messages[0].GetProperty("content").GetArrayLength()), Is.EqualTo(("assistant", 1)));
                Assert.That((block.GetProperty("type").GetString(), block.GetProperty("content").GetString(), block.GetProperty("signature").GetString()),
                    Is.EqualTo(("compaction", "They compare cities.", "sig-c")));
                Assert.That(block.GetProperty("cache_control").GetProperty("type").GetString(), Is.EqualTo("ephemeral"));
                Assert.That(messages[1].GetProperty("content")[0].GetProperty("text").GetString(), Is.EqualTo("Weather?"), "what stays follows as it was");
                Assert.That(messages[2].GetProperty("content")[0].GetProperty("signature").GetString(), Is.EqualTo("sig-1"));
                Assert.That(handler.Beta, Is.EqualTo(BETA), "every request that holds it needs the beta");
                Assert.That(handler.RequestJson.Split("cache_control"), Has.Length.LessThanOrEqualTo(5), "the service takes four marks");
            });
        }

        [TestCase("claude-haiku-4-5", "anthropic")]
        [TestCase("claude-opus-5-6", "other")]
        public async Task WhereItIsNotTakenItGoesAsTextTest(string model, string provider)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var request = Summed();
            request.Messages[0].ContinuationProvider = provider;

            await Provider(handler, model).ConverseAsync(request);

            var first = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("messages")[0];
            Assert.That((first.GetProperty("role").GetString(), first.GetProperty("content")[0].GetProperty("text").GetString()), Is.EqualTo(("user", "Summed up: they compare cities.")));
            Assert.That(handler.RequestJson, Does.Not.Contain("sig-c"));
            Assert.That(handler.Beta, Is.Empty);
        }

        [Test]
        public async Task ASummaryTheServiceTakesBackNoMoreGoesAsTextTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));

            var response = await Provider(handler).ConverseAsync(Summed());

            Assert.Multiple(() =>
            {
                Assert.That((handler.Calls, response.IsContinuationDropped, response.Message.Text), Is.EqualTo((2, true, "Fine.")));
                Assert.That(handler.RequestJson, Does.Contain("Summed up: they compare cities.").And.Not.Contain("sig-c").And.Not.Contain("sig-1"));
                Assert.That(handler.Beta, Is.Empty);
            });
        }

        [Test]
        public async Task ThinkingNotTakenBackIsDroppedAndTheSummaryStaysTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, THINKING_REFUSAL));

            var response = await Provider(handler).ConverseAsync(Summed());

            Assert.That(response.IsContinuationDropped, Is.True);
            Assert.That(handler.Beta, Is.EqualTo(BETA + ",thinking-binding-controls-2026-08-01"), "one header for both");
            Assert.That(handler.RequestJson, Does.Contain("sig-c"));
        }

        [Test]
        public void AnotherRefusalIsNotAskedAgainTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));
            var request = Conversation();
            request.IsCompaction = true;

            Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler).ConverseAsync(request));

            Assert.That(handler.Calls, Is.EqualTo(1), "a summary refused is the caller's to ask for otherwise");
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, string model = "claude-opus-5-6")
        {
            return new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = model, MaximumRetries = 0 }, new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Conversation(bool ends = false)
        {
            var messages = new List<IntelligenceMessage>
            {
                IntelligenceMessage.User("Weather?"),
                new() { Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("It is 21 °C.")], Continuation = THINKING, ContinuationProvider = "anthropic" }
            };
            if (ends)
                messages.Add(IntelligenceMessage.User("And tomorrow?"));

            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", MaximumOutputTokens = 1000, Messages = messages,
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = """{"type":"object"}""" }]
            };
        }

        private static IntelligenceConversationRequest Summed()
        {
            var request = Conversation(ends: true);
            request.Messages = request.Messages.Prepend(new IntelligenceMessage
            {
                Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("Summed up: they compare cities.") { IsContext = true }], SummaryTo = "m2",
                Continuation = $$"""[{"at":0,"block":{{BLOCK}}}]""", ContinuationProvider = "anthropic"
            }).ToList();
            return request;
        }

        #endregion
    }
}
