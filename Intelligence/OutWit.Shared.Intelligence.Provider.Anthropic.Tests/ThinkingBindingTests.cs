using System.Net;
using System.Text.Json;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Exceptions;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// Claude takes its thinking back only after what it first came after. A conversation that only grows goes as the one
    /// before it with more at the end; one whose beginning changed (a tool reworded by a newer version of the application)
    /// is refused, asked once more without the thinking the service would not take, and says so in its answer.
    /// </summary>
    [TestFixture]
    public sealed class ThinkingBindingTests
    {
        #region Constants

        private const string REFUSAL = """
            {"type":"error","error":{"type":"invalid_request_error","message":"messages.1.content.0: Invalid `signature` in `thinking` block. The block is bound to a different conversation. Remove the block, or set `thinking.block_binding.prefix_mismatch_behavior` to \"drop_block\"."}}
            """;

        private const string OTHER_REFUSAL = """{"type":"error","error":{"type":"invalid_request_error","message":"max_tokens: too large"}}""";

        private const string ANSWER = """{"model":"claude-opus-5-6","stop_reason":"end_turn","content":[{"type":"text","text":"Fine."}],"usage":{"input_tokens":42,"output_tokens":17}}""";

        // The marks of the service's cache move with the conversation's end, and are not part of what the thinking is held to.
        private const string CACHED = ""","cache_control":{"type":"ephemeral"}""";

        private const string THINKING = """[{"at":0,"block":{"type":"thinking","thinking":"","signature":"sig-1"}}]""";

        #endregion

        #region Prefix Tests

        [Test]
        public async Task AConversationThatGrewGoesAsItWentWithMoreAtItsEndTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var said = Conversation().Messages.ToList();
            var requests = new List<JsonElement>();
            foreach (var count in new[] { 1, 3, 5 })
            {
                var request = Conversation();
                request.Messages = said.Take(count).ToList();
                await Provider(handler, "claude-opus-5-6").ConverseAsync(request);
                requests.Add(JsonDocument.Parse(handler.RequestJson.Replace(CACHED, string.Empty)).RootElement);
            }

            for (var index = 1; index < requests.Count; index++)
            {
                var (before, now) = (requests[index - 1], requests[index]);
                Assert.Multiple(() =>
                {
                    Assert.That(now.GetProperty("system").GetRawText(), Is.EqualTo(before.GetProperty("system").GetRawText()));
                    Assert.That(now.GetProperty("tools").GetRawText(), Is.EqualTo(before.GetProperty("tools").GetRawText()));
                    Assert.That(Raw(now).Take(Raw(before).Length), Is.EqualTo(Raw(before)));
                });
            }
        }

        #endregion

        #region Refusal Tests

        [Test]
        public async Task ThinkingBoundElsewhereIsDroppedAndTheTurnAskedOnceMoreTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));

            var response = await Provider(handler, "claude-opus-5-6").ConverseAsync(Conversation());

            var sent = JsonDocument.Parse(handler.RequestJson).RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(handler.Calls, Is.EqualTo(2));
                Assert.That(response.IsContinuationDropped, Is.True);
                Assert.That(response.Message.Text, Is.EqualTo("Fine."));
                Assert.That(sent.GetProperty("thinking").GetProperty("type").GetString(), Is.EqualTo("adaptive"));
                Assert.That(sent.GetProperty("thinking").GetProperty("block_binding").GetProperty("prefix_mismatch_behavior").GetString(), Is.EqualTo("drop_block"));
                Assert.That(sent.GetProperty("output_config").GetProperty("effort").GetString(), Is.EqualTo("low"), "the rest of the request is as it was");
                Assert.That(Raw(sent), Is.EqualTo(Raw(JsonDocument.Parse(handler.Requests[0]).RootElement)), "the service drops the blocks: what it can still use, it uses");
                Assert.That(handler.Beta, Does.Contain("thinking-binding-controls-2026-08-01"));
            });
        }

        [Test]
        public async Task AModelWhoseThinkingIsOffIsAskedAgainWithoutTheBlocksTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));

            var response = await Provider(handler, "claude-sonnet-5-5").ConverseAsync(Conversation());

            var sent = JsonDocument.Parse(handler.RequestJson).RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(response.IsContinuationDropped, Is.True);
                Assert.That(sent.GetProperty("thinking").GetProperty("type").GetString(), Is.EqualTo("between_tools"));
                Assert.That(handler.RequestJson, Does.Not.Contain("sig-1"));
                Assert.That(handler.Beta, Is.Empty);
            });
        }

        [Test]
        public async Task AStreamRefusedForItsThinkingIsAskedAgainTooTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = """
                    event: message_start
                    data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[],"stop_reason":null,"usage":{"input_tokens":30,"output_tokens":1}}}

                    event: content_block_start
                    data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":"Fine."}}

                    event: message_stop
                    data: {"type":"message_stop"}


                    """.ReplaceLineEndings("\n")
            };
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));

            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in Provider(handler, "claude-opus-5-6").StreamAsync(Conversation()))
                events.Add(item);

            Assert.Multiple(() =>
            {
                Assert.That(handler.Calls, Is.EqualTo(2));
                Assert.That(events.Count(item => item.Kind == IntelligenceStreamEventKind.Started), Is.EqualTo(1), "the caller sees one answer");
                Assert.That(events[^1].Response!.IsContinuationDropped, Is.True);
                Assert.That(events[^1].Response!.Message.Text, Is.EqualTo("Fine."));
            });
        }

        [Test]
        public void ARefusalOfAnotherKindIsNotAskedAgainTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, OTHER_REFUSAL));

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, "claude-opus-5-6").ConverseAsync(Conversation()));

            Assert.That((error!.Code, error.StatusCode, handler.Calls), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, (int?)400, 1)));
        }

        [Test]
        public void ARequestRefusedTwiceFailsTest()
        {
            var handler = new HttpMessageHandlerFixture();
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));
            handler.Answers.Enqueue((HttpStatusCode.BadRequest, REFUSAL));

            var error = Assert.ThrowsAsync<IntelligenceTransportException>(async () => await Provider(handler, "claude-opus-5-6").ConverseAsync(Conversation()));

            Assert.That((error!.Code, handler.Calls), Is.EqualTo((IntelligenceTransportErrorCode.Rejected, 2)), "once more, and no more");
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, string model)
        {
            return new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = model, MaximumRetries = 0 }, new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Conversation()
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = "You answer about the weather.", MaximumOutputTokens = 1000,
                Messages =
                [
                    new IntelligenceMessage { Role = IntelligenceRole.User, Parts = [new IntelligenceTextPart("Weather?"), new IntelligenceTextPart("[page r1] runs") { IsContext = true }] },
                    new IntelligenceMessage
                    {
                        Role = IntelligenceRole.Assistant, Parts = [new IntelligenceToolCallPart("toolu_1", "weather", """{"city":"Haifa"}""")],
                        Continuation = THINKING, ContinuationProvider = "anthropic"
                    },
                    IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "21 °C")),
                    new IntelligenceMessage
                    {
                        Role = IntelligenceRole.Assistant, Parts = [new IntelligenceTextPart("It is 21 °C.")],
                        Continuation = THINKING.Replace("sig-1", "sig-2"), ContinuationProvider = "anthropic"
                    },
                    IntelligenceMessage.User("And tomorrow?")
                ],
                Tools = [new IntelligenceToolDeclaration { Name = "weather", Description = "The weather in a city.", InputSchema = """{"type":"object"}""" }]
            };
        }

        private static string[] Raw(JsonElement request)
        {
            return request.GetProperty("messages").EnumerateArray().Select(message => message.GetRawText()).ToArray();
        }

        #endregion
    }
}
