using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OutWit.Shared.Intelligence.Agent.Model;
using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The tools the model is offered. Those it is told of at once are fixed when the session opens: every request of the
    /// session names them, in the order of their names, since the models that hold their thinking to what came before it
    /// refuse a request whose tools changed, and what a service cached of a conversation begins with them. A deferred tool
    /// the model looks for first: where the service searches itself, all of them go with each request, marked, and one
    /// registered later joins them; elsewhere the session has a tool that finds them, and those found are told from then on,
    /// after the others. A tool that cannot be used at the moment is still offered, and its call is answered so.
    /// </summary>
    internal sealed class IntelligenceAgentOffer
    {
        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly IntelligenceAgentSessionOptions m_options;

        private readonly List<IntelligenceToolDeclaration> m_told;

        private readonly HashSet<string> m_names;

        // Whether the service searches among the deferred tools itself, and whether the session's own tool does.
        private readonly bool m_isServiceSearching;

        private readonly bool m_isSearching;

        #endregion

        #region Constructors

        public IntelligenceAgentOffer(IIntelligenceToolRegistry registry, IntelligenceAgentSessionOptions options)
        {
            m_registry = registry;
            m_options = options;
            var tools = Offered().ToList();
            var deferred = tools.Where(tool => tool.IsDeferred).ToList();
            var isService = options.Provider.Capabilities.StateOf(IntelligenceCapability.DeferredTools) == IntelligenceCapabilityState.Supported;
            m_isServiceSearching = deferred.Count > 0 && isService;
            m_isSearching = deferred.Count > 0 && !isService;
            SearchRule = deferred.Count > 0 ? IntelligenceAgentSearch.Rule(deferred, isService) : null;

            var told = tools.Where(tool => !tool.IsDeferred || m_isServiceSearching).Select(Declared).ToList();
            if (options.Questions is not null)
                told.Add(Own(IntelligenceAgentQuestions.Tool, tools, "asks the person"));
            if (m_isSearching)
                told.Add(Own(IntelligenceAgentSearch.Tool(deferred), tools, "finds its deferred tools"));

            m_told = told.OrderBy(tool => tool.Name, StringComparer.Ordinal).ToList();
            m_names = m_told.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
            if (m_isSearching)
                foreach (var name in IntelligenceAgentSearch.Before(options.History))
                    Tell(name);
        }

        #endregion

        #region Functions

        /// <summary>
        /// The tools of the next request.
        /// </summary>
        /// <returns>The tools: those told at once in the order of their names, then what came since.</returns>
        public IReadOnlyList<IntelligenceToolDeclaration> Told()
        {
            // A deferred tool that nobody found is no part of what thinking and cache are held to, so one may join.
            if (m_isServiceSearching)
                foreach (var tool in Offered().Where(tool => tool.IsDeferred && !m_names.Contains(tool.Name)).OrderBy(tool => tool.Name, StringComparer.Ordinal))
                    Tell(tool);

            return m_told.ToArray();
        }

        /// <summary>
        /// Why a call of a tool cannot go to the host's dispatcher now.
        /// </summary>
        /// <param name="name">The tool the model named.</param>
        /// <returns>Why, for the model to read; null when it can.</returns>
        public string? WhyNot(string name)
        {
            if (IsQuestion(name) || IsSearch(name))
                return null;

            // A deferred tool called by its right name is called, however the model came by the name.
            var tool = m_registry.Snapshot().Find(name);
            if (!m_names.Contains(name) && !(m_isSearching && tool is { Definition.IsDeferred: true }))
                return $"there is no tool '{name}' among those offered";

            if (tool is null)
                return $"the tool '{name}' is no longer here";

            return m_options.Offers?.Invoke(tool) ?? true ? null : $"the tool '{name}' cannot be used at the moment";
        }

        /// <summary>
        /// Tells the model of a deferred tool from the next request on, when it was not told of it yet.
        /// </summary>
        /// <param name="name">The tool's name.</param>
        public void Tell(string name)
        {
            if (m_isSearching && !m_names.Contains(name) && Offered().FirstOrDefault(tool => tool.IsDeferred && string.Equals(tool.Name, name, StringComparison.Ordinal)) is { } tool)
                Tell(tool);
        }

        /// <summary>
        /// Answers the model's search among the deferred tools; those found are told from the next request on.
        /// </summary>
        /// <param name="arguments">The call's arguments.</param>
        /// <returns>The answer.</returns>
        public IntelligenceToolResult Find(JsonElement arguments)
        {
            var result = IntelligenceAgentSearch.Find(arguments, Offered().Where(tool => tool.IsDeferred).ToList(), out var found);
            foreach (var tool in found.Where(tool => !m_names.Contains(tool.Name)))
                Tell(tool);

            return result;
        }

        /// <summary>
        /// Whether a call is the session's own question to the person, and not one for the host's dispatcher.
        /// </summary>
        /// <param name="name">The tool the model named.</param>
        /// <returns>True when it is.</returns>
        public bool IsQuestion(string name)
        {
            return m_options.Questions is not null && string.Equals(name, IntelligenceQuestion.TOOL_NAME, StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether a call is the session's own search among the deferred tools.
        /// </summary>
        /// <param name="name">The tool the model named.</param>
        /// <returns>True when it is.</returns>
        public bool IsSearch(string name)
        {
            return m_isSearching && string.Equals(name, IntelligenceAgentRuntime.FIND_TOOLS, StringComparison.Ordinal);
        }

        /// <summary>
        /// The limit a tool sets its calls, which is not the turn's.
        /// </summary>
        /// <param name="name">The tool.</param>
        /// <returns>The limit; null when it sets none.</returns>
        public TimeSpan? LimitOf(string name)
        {
            return m_registry.Snapshot().Find(name)?.Definition.MaximumTime;
        }

        private void Tell(IntelligenceToolDefinition tool)
        {
            m_told.Add(Declared(tool));
            m_names.Add(tool.Name);
        }

        private IEnumerable<IntelligenceToolDefinition> Offered()
        {
            return m_registry.Snapshot().Tools.Where(tool => m_options.Offers?.Invoke(tool) ?? true).Select(tool => tool.Definition);
        }

        private IntelligenceToolDeclaration Declared(IntelligenceToolDefinition tool)
        {
            return new IntelligenceToolDeclaration
            {
                Name = tool.Name, Description = tool.Description, InputSchema = tool.InputSchema, IsDeferred = tool.IsDeferred && m_isServiceSearching
            };
        }

        // A tool of the session itself: the application may offer none of its name.
        private IntelligenceToolDeclaration Own(IntelligenceToolDeclaration own, IEnumerable<IntelligenceToolDefinition> tools, string what)
        {
            return tools.Any(tool => string.Equals(tool.Name, own.Name, StringComparison.Ordinal))
                ? throw new ArgumentException($"the session {what} with its own tool '{own.Name}', and the application offers one of that name", "options")
                : own;
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the instructions say of the deferred tools, the same in every request of the session; null when there are none.
        /// </summary>
        public string? SearchRule { get; }

        #endregion
    }
}
