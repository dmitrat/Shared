using System;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Tools.Schema;
using OutWit.Shared.Intelligence.Tools.Utils;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// What a tool is, without how it runs: the owner that contributes it, its name and words for people and models,
    /// the canonical schema of its arguments (and of its answer, when it declares one), and what a call does. The
    /// definition is data; the handler is given beside it in a <see cref="IntelligenceToolContribution"/>.
    /// </summary>
    public sealed class IntelligenceToolDefinition : ModelBase
    {
        #region Constants

        private static readonly TimeSpan LONGEST = TimeSpan.FromDays(1);

        /// <summary>
        /// The schema of a tool that takes no arguments.
        /// </summary>
        public const string NO_ARGUMENTS = "{\"type\":\"object\"}";

        /// <summary>
        /// The contract version of a tool that names none.
        /// </summary>
        public const string FIRST_VERSION = "1";

        #endregion

        #region Functions

        /// <summary>
        /// What is wrong with the definition, said once, before it is registered.
        /// </summary>
        /// <returns>The problem in words; null when there is none.</returns>
        public string? Problem()
        {
            if (!IntelligenceToolName.IsValid(Name))
                return $"'{Name}' is not a tool name: letters, digits, '_' and '-', up to {IntelligenceToolName.MAXIMUM_LENGTH} characters";

            if (!Enum.IsDefined(typeof(IntelligenceToolEffect), Effect) || !Enum.IsDefined(typeof(IntelligenceToolDataClass), DataClass)
                || !Enum.IsDefined(typeof(IntelligenceToolAffinity), Affinity) || !Enum.IsDefined(typeof(IntelligenceToolReplay), Replay))
                return $"the tool '{Name}' declares a value its enumerations do not have";

            if (MaximumTime is { } time && (time <= TimeSpan.Zero || time > LONGEST))
                return $"the tool '{Name}' declares a time that is none: more than zero, up to {LONGEST.TotalDays:0} days";

            return null;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolDefinition other &&
                   string.Equals(Owner, other.Owner, StringComparison.Ordinal) &&
                   string.Equals(Name, other.Name, StringComparison.Ordinal) &&
                   string.Equals(Version, other.Version, StringComparison.Ordinal) &&
                   string.Equals(Title, other.Title, StringComparison.Ordinal) &&
                   string.Equals(Description, other.Description, StringComparison.Ordinal) &&
                   string.Equals(InputSchema, other.InputSchema, StringComparison.Ordinal) &&
                   string.Equals(OutputSchema, other.OutputSchema, StringComparison.Ordinal) &&
                   Effect == other.Effect && DataClass == other.DataClass && Affinity == other.Affinity && Replay == other.Replay &&
                   MaximumTime == other.MaximumTime && string.Equals(Group, other.Group, StringComparison.Ordinal) && IsDeferred == other.IsDeferred;
        }

        /// <inheritdoc />
        public override IntelligenceToolDefinition Clone()
        {
            return new IntelligenceToolDefinition
            {
                Owner = Owner, Name = Name, Version = Version, Title = Title, Description = Description,
                InputSchema = InputSchema, OutputSchema = OutputSchema,
                Effect = Effect, DataClass = DataClass, Affinity = Affinity, Replay = Replay, MaximumTime = MaximumTime,
                Group = Group, IsDeferred = IsDeferred
            };
        }

        #endregion

        #region Properties

        /// <summary>
        /// Who contributes the tool: the host, or a module by its own id. Given by the host, never by a caller.
        /// </summary>
        public string Owner { get; set; } = string.Empty;

        /// <summary>
        /// The tool's name, unique in a catalog (<c>events_select_next</c>).
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// The version of the tool's contract: its arguments, its answer and what a call does.
        /// </summary>
        public string Version { get; set; } = FIRST_VERSION;

        /// <summary>
        /// A short title for people; empty when the name says enough.
        /// </summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// What the tool does, what it needs and what it returns, for a model and for people.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// The canonical JSON schema of the arguments object (<see cref="IntelligenceToolSchema"/> says which part of
        /// JSON Schema is held).
        /// </summary>
        public string InputSchema { get; set; } = NO_ARGUMENTS;

        /// <summary>
        /// The canonical JSON schema of the answer, when the tool declares one: an answer that breaks it is a failure.
        /// </summary>
        public string? OutputSchema { get; set; }

        /// <summary>
        /// What a call does in the application.
        /// </summary>
        public IntelligenceToolEffect Effect { get; set; } = IntelligenceToolEffect.Read;

        /// <summary>
        /// How sensitive what a call returns may be.
        /// </summary>
        public IntelligenceToolDataClass DataClass { get; set; } = IntelligenceToolDataClass.Internal;

        /// <summary>
        /// Where a call must run.
        /// </summary>
        public IntelligenceToolAffinity Affinity { get; set; } = IntelligenceToolAffinity.Any;

        /// <summary>
        /// Whether a call may be made again after its outcome was lost.
        /// </summary>
        public IntelligenceToolReplay Replay { get; set; } = IntelligenceToolReplay.ReadOnly;

        /// <summary>
        /// How long a call may take, for a tool that takes long (the analysis of a day's record): the dispatcher cancels one
        /// that takes longer, and an agent's turn does not count the call's time as its own. Null for a tool that answers in a
        /// moment: its time is that of whoever calls it.
        /// </summary>
        public TimeSpan? MaximumTime { get; set; }

        /// <summary>
        /// What the tool belongs with, in a word or two for a model and for people (<c>reports</c>): a search among many tools
        /// names the groups there are. Empty for none.
        /// </summary>
        public string Group { get; set; } = string.Empty;

        /// <summary>
        /// Whether a model is not told of the tool until it looks for it: for one of many, seldom needed, whose description and
        /// schema would be read with every request.
        /// </summary>
        public bool IsDeferred { get; set; }

        #endregion
    }
}
