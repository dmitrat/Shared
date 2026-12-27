using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A tool as a model is told of it: the name, what it does and the JSON schema of its arguments. A declaration has
    /// no way to run anything: the host runs the tool a model calls.
    /// </summary>
    public sealed class IntelligenceToolDeclaration : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolDeclaration other && string.Equals(Name, other.Name, StringComparison.Ordinal) &&
                   string.Equals(Description, other.Description, StringComparison.Ordinal) && string.Equals(InputSchema, other.InputSchema, StringComparison.Ordinal) &&
                   IsDeferred == other.IsDeferred;
        }

        /// <inheritdoc />
        public override IntelligenceToolDeclaration Clone()
        {
            return new IntelligenceToolDeclaration { Name = Name, Description = Description, InputSchema = InputSchema, IsDeferred = IsDeferred };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The tool's name.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// What the tool does, for the model.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// The JSON schema of the arguments object.
        /// </summary>
        public string InputSchema { get; set; } = "{\"type\":\"object\"}";

        /// <summary>
        /// Whether the model is told of the tool only once it looked for it, by a search of the service's own. An endpoint
        /// without <see cref="IntelligenceCapability.DeferredTools"/> tells it at once, like any other.
        /// </summary>
        public bool IsDeferred { get; set; }

        #endregion
    }
}
