using System.Text.Json;
using System.Text.Json.Nodes;
using OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests
{
    /// <summary>
    /// Claude searches itself among the tools it is not told of at once: they go marked, what it searched and found goes back
    /// where it stood, and nothing of it goes back that the service would refuse.
    /// </summary>
    [TestFixture]
    public sealed class ToolSearchTests
    {
        #region Constants

        private const string USE = """{"type":"server_tool_use","id":"srvtoolu_1","name":"tool_search_tool_bm25","input":{"query":"next event"}}""";

        private const string FOUND =
            """{"type":"tool_search_tool_result","tool_use_id":"srvtoolu_1","content":{"type":"tool_search_tool_search_result","tool_references":[{"type":"tool_reference","tool_name":"events_next"},{"type":"tool_reference","tool_name":"map_open"}]}}""";

        private const string THINKING = """{"type":"thinking","thinking":"","signature":"sig-1"}""";

        private const string CALL = """{"type":"tool_use","id":"toolu_1","name":"events_next","input":{}}""";

        private const string SEARCHED = $$$"""
            {"model":"claude-opus-5-6","stop_reason":"tool_use","content":[{{{THINKING}}},{"type":"text","text":"Let me look."},{{{USE}}},{{{FOUND}}},{{{CALL}}}],"usage":{"input_tokens":42,"output_tokens":17}}
            """;

        private const string ANSWER = """{"model":"claude-opus-5-6","stop_reason":"end_turn","content":[{"type":"text","text":"Fine."}],"usage":{"input_tokens":42,"output_tokens":17}}""";

        #endregion

        #region Declaration Tests

        [TestCase("You operate an application.")]
        [TestCase("")]
        public async Task DeferredToolsGoMarkedAfterTheSearchTest(string instructions)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };

            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Hi")], instructions));

            var tools = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("tools");
            Assert.Multiple(() =>
            {
                Assert.That(tools.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()), Is.EqualTo(new[] { "weather", "tool_search_tool_bm25", "events_next", "map_open" }));
                Assert.That(tools[1].GetProperty("type").GetString(), Is.EqualTo("tool_search_tool_bm25_20251119"));
                Assert.That(tools[0].TryGetProperty("defer_loading", out _), Is.False);
                Assert.That(tools[2].GetProperty("defer_loading").GetBoolean() && tools[3].GetProperty("defer_loading").GetBoolean(), Is.True);
                Assert.That(tools[2].GetProperty("description").GetString(), Is.EqualTo("The events_next. (events next)"), "the service searches in the words of each");
                Assert.That(tools[0].GetProperty("description").GetString(), Is.EqualTo("The weather."));
                Assert.That(tools[1].TryGetProperty("cache_control", out _), Is.EqualTo(instructions.Length == 0), "a mark on a deferred tool is refused");
                Assert.That(tools[2].TryGetProperty("cache_control", out _) || tools[3].TryGetProperty("cache_control", out _), Is.False);
                Assert.That(handler.Beta, Is.Empty);
            });
        }

        // Asked for "rename", the service did not find report_rename by its name (2026-12-27): it takes the name for one word.
        [TestCase("report_rename", "Gives it another name.", "Gives it another name. (report rename)")]
        [TestCase("report-rename", "Gives it another name.", "Gives it another name. (report rename)")]
        [TestCase("reportRename", "Gives it another name.", "Gives it another name. (report rename)")]
        [TestCase("report_rename", "", "(report rename)")]
        [TestCase("rename", "Gives it another name.", "Gives it another name.")]
        public async Task ADeferredToolIsFoundByTheWordsOfItsNameTest(string name, string description, string told)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var request = Turn([IntelligenceMessage.User("Hi")]);
            request.Tools = [new IntelligenceToolDeclaration { Name = name, Description = description, IsDeferred = true }];

            await Provider(handler).ConverseAsync(request);

            Assert.That(JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("tools")[1].GetProperty("description").GetString(), Is.EqualTo(told));
            Assert.That(request.Tools[0].Description, Is.EqualTo(description), "the caller's own stays as it is");
        }

        [Test]
        public async Task AModelThatDoesNotSearchIsToldOfAllTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };

            await Provider(handler, "claude-sonnet-4-5").ConverseAsync(Turn([IntelligenceMessage.User("Hi")]));

            var tools = JsonDocument.Parse(handler.RequestJson).RootElement.GetProperty("tools");
            Assert.That(tools.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()), Is.EqualTo(new[] { "events_next", "map_open", "weather" }), "in the caller's order");
            Assert.That(handler.RequestJson, Does.Not.Contain("defer_loading"));
        }

        [TestCase("claude-opus-5-6", true)]
        [TestCase("claude-haiku-5-5", true)]
        [TestCase("claude-haiku-4-5-20251001", true)]
        [TestCase("claude-sonnet-4-5", false)]
        public void TheModelsThatSearchAreKnownTest(string model, bool isSearching)
        {
            Assert.That(Provider(new HttpMessageHandlerFixture(), model).Capabilities.Supports(IntelligenceCapability.DeferredTools), Is.EqualTo(isSearching));
        }

        #endregion

        #region Search Tests

        [Test]
        public async Task ASearchGoesBackWhereItStoodTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = SEARCHED };
            var response = await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next")]));
            handler.RawResponse = ANSWER;

            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), response.Message, IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "{}"))]));

            Assert.That((response.Message.Text, response.Message.ToolCalls.Single().Name), Is.EqualTo(("Let me look.", "events_next")), "the search is no call of the application's");
            Assert.That(JsonNode.DeepEquals(Said(handler), JsonNode.Parse($$"""[{{THINKING}},{"type":"text","text":"Let me look."},{{USE}},{{FOUND}},{{CALL}}]""")), Is.True, "in its order, as it came");
        }

        [Test]
        public async Task AStreamedSearchIsGatheredWholeTest()
        {
            var handler = new HttpMessageHandlerFixture
            {
                ContentType = "text/event-stream",
                RawResponse = """
                    event: message_start
                    data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[],"stop_reason":null,"usage":{"input_tokens":42,"output_tokens":1}}}

                    event: content_block_start
                    data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

                    event: content_block_delta
                    data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Let me look."}}

                    event: content_block_stop
                    data: {"type":"content_block_stop","index":0}

                    event: content_block_start
                    data: {"type":"content_block_start","index":1,"content_block":{"type":"server_tool_use","id":"srvtoolu_1","name":"tool_search_tool_bm25","input":{}}}

                    event: content_block_delta
                    data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"query\":\"next"}}

                    event: content_block_delta
                    data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":" event\"}"}}

                    event: content_block_stop
                    data: {"type":"content_block_stop","index":1}

                    event: content_block_start
                    data: {"type":"content_block_start","index":2,"content_block":FOUND}

                    event: content_block_stop
                    data: {"type":"content_block_stop","index":2}

                    event: content_block_start
                    data: {"type":"content_block_start","index":3,"content_block":CALL}

                    event: content_block_stop
                    data: {"type":"content_block_stop","index":3}

                    event: message_delta
                    data: {"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":17,"output_tokens_details":{"thinking_tokens":5}}}

                    event: message_stop
                    data: {"type":"message_stop"}


                    """.Replace("FOUND", FOUND).Replace("CALL", CALL).ReplaceLineEndings("\n")
            };

            var events = new List<IntelligenceStreamEvent>();
            await foreach (var item in Provider(handler).StreamAsync(Turn([IntelligenceMessage.User("Next")])))
                events.Add(item);
            var response = events[^1].Response!;
            handler.RawResponse = ANSWER;
            handler.ContentType = "application/json";
            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), response.Message, IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "{}"))]));

            Assert.That(events.Count(item => item.Kind == IntelligenceStreamEventKind.ToolCallStarted), Is.EqualTo(1), "the search is not told as a call");
            Assert.That((response.Usage!.OutputTokens, response.Usage.ReasoningTokens), Is.EqualTo(((int?)17, (int?)5)));
            Assert.That(JsonNode.DeepEquals(Said(handler), JsonNode.Parse($$"""[{"type":"text","text":"Let me look."},{{USE}},{{FOUND}},{{CALL}}]""")), Is.True);
        }

        [Test]
        public async Task ASearchStillToBeAnsweredGoesBackTest()
        {
            // Beside a call of the application's tool the service searches only after it was answered.
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var asked = Assistant($"[{Kept(0, USE)}]", new IntelligenceToolCallPart("toolu_1", "weather", "{}"));
            var answers = IntelligenceMessage.Tools(new IntelligenceToolResultPart("toolu_1", "{}"));

            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), asked, answers]));
            var before = handler.RequestJson;
            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), asked, answers, Assistant($"[{Kept(0, FOUND)}]", new IntelligenceTextPart("Found.")), IntelligenceMessage.User("Well?")]));

            Assert.That(before, Does.Contain("srvtoolu_1"));
            Assert.That(handler.RequestJson.Split("srvtoolu_1"), Has.Length.EqualTo(3), "and then with what it found");
        }

        [Test]
        public async Task ASearchNeverAnsweredStaysBehindTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };

            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), Assistant($"[{Kept(1, USE)}]", new IntelligenceTextPart("Let me")), IntelligenceMessage.User("Well?")]));

            Assert.That(handler.RequestJson, Does.Not.Contain("srvtoolu_1").And.Contain("Let me"));
        }

        [Test]
        public async Task AToolNoLongerHereIsNoLongerFoundTest()
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var request = Turn([IntelligenceMessage.User("Next"), Assistant($"[{Kept(0, USE)},{Kept(0, FOUND)}]", new IntelligenceTextPart("Found.")), IntelligenceMessage.User("Well?")]);
            request.Tools = request.Tools.Where(tool => tool.Name != "map_open").ToList();

            await Provider(handler).ConverseAsync(request);

            Assert.That(handler.RequestJson, Does.Contain("srvtoolu_1").And.Not.Contain("map_open"), "the service refuses a name it does not know");
            Assert.That(request.Messages[1].Continuation, Does.Contain("map_open"), "the conversation itself keeps it");
        }

        [Test]
        public async Task ASearchThatFoundItselfGoesBackAsItCameTest()
        {
            // The service names its own search when nothing else has the words, and refused the thinking after it once that was left out (2026-12-27).
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var found = FOUND.Replace("map_open", "tool_search_tool_bm25");

            await Provider(handler).ConverseAsync(Turn([IntelligenceMessage.User("Next"), Assistant($"[{Kept(0, USE)},{Kept(0, found)},{Kept(0, THINKING)}]", new IntelligenceTextPart("Found.")), IntelligenceMessage.User("Well?")]));

            Assert.That(JsonNode.DeepEquals(Said(handler), JsonNode.Parse($$"""[{{USE}},{{found}},{{THINKING}},{"type":"text","text":"Found."}]""")), Is.True);
        }

        [TestCase("claude-sonnet-4-5", true)]
        [TestCase("claude-opus-5-6", false)]
        public async Task ARequestThatDoesNotSearchHoldsNoSearchTest(string model, bool isDeferred)
        {
            var handler = new HttpMessageHandlerFixture { RawResponse = ANSWER };
            var request = Turn([IntelligenceMessage.User("Next"), Assistant($"[{Kept(0, THINKING)},{Kept(0, USE)},{Kept(0, FOUND)}]", new IntelligenceTextPart("Found.")), IntelligenceMessage.User("Well?")]);
            foreach (var tool in request.Tools)
                tool.IsDeferred &= isDeferred;

            await Provider(handler, model).ConverseAsync(request);

            Assert.That(handler.RequestJson, Does.Not.Contain("srvtoolu_1").And.Contain("sig-1"));
        }

        #endregion

        #region Tools

        private static IntelligenceProviderAnthropic Provider(HttpMessageHandlerFixture handler, string model = "claude-opus-5-6")
        {
            return new IntelligenceProviderAnthropic(new IntelligenceConnection { ModelId = model, MaximumRetries = 0 }, new KeySourceFixture("test-key-not-real"), new HttpClient(handler));
        }

        private static IntelligenceConversationRequest Turn(IReadOnlyList<IntelligenceMessage> messages, string instructions = "You operate an application.")
        {
            return new IntelligenceConversationRequest
            {
                Label = "chat", Instructions = instructions, MaximumOutputTokens = 1000, Messages = messages, Tools = [Tool("events_next", true), Tool("map_open", true), Tool("weather", false)]
            };
        }

        private static IntelligenceToolDeclaration Tool(string name, bool isDeferred)
        {
            return new IntelligenceToolDeclaration { Name = name, Description = $"The {name}.", IsDeferred = isDeferred };
        }

        private static IntelligenceMessage Assistant(string continuation, IntelligencePart part)
        {
            return new IntelligenceMessage { Role = IntelligenceRole.Assistant, Parts = [part], Continuation = continuation, ContinuationProvider = "anthropic" };
        }

        private static string Kept(int at, string block)
        {
            return $$"""{"at":{{at}},"block":{{block}}}""";
        }

        private static JsonNode? Said(HttpMessageHandlerFixture handler)
        {
            return JsonNode.Parse(handler.RequestJson)!["messages"]![1]!["content"];
        }

        #endregion
    }
}
