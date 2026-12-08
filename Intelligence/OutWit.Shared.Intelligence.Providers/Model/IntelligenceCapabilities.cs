using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// What an endpoint and model can do in a conversation, each with where that is known from. A model's or a
    /// vendor's name proves nothing (a compatible server may lack what its model has elsewhere): what is not stated is
    /// <see cref="IntelligenceCapabilityState.Unknown"/>, which a restricted use takes as unsupported.
    /// </summary>
    public sealed class IntelligenceCapabilities : ModelBase
    {
        #region Fields

        private readonly Dictionary<IntelligenceCapability, (IntelligenceCapabilityState State, IntelligenceCapabilitySource Source)> m_states = new();

        #endregion

        #region Functions

        /// <summary>
        /// Capabilities a provider knows of its vendor's protocol.
        /// </summary>
        /// <param name="states">Each capability and its state.</param>
        /// <returns>The capabilities.</returns>
        public static IntelligenceCapabilities Known(params (IntelligenceCapability Capability, IntelligenceCapabilityState State)[] states)
        {
            var capabilities = new IntelligenceCapabilities();
            foreach (var (capability, state) in states)
                capabilities.m_states[capability] = (state, IntelligenceCapabilitySource.AdapterKnown);

            return capabilities;
        }

        /// <summary>
        /// These capabilities with one stated otherwise.
        /// </summary>
        /// <param name="capability">The capability.</param>
        /// <param name="state">Its state.</param>
        /// <param name="source">Where that is known from.</param>
        /// <returns>New capabilities; these do not change.</returns>
        public IntelligenceCapabilities With(IntelligenceCapability capability, IntelligenceCapabilityState state, IntelligenceCapabilitySource source)
        {
            var copy = Clone();
            copy.m_states[capability] = (state, source);
            return copy;
        }

        /// <summary>
        /// Whether a capability is there.
        /// </summary>
        /// <param name="capability">The capability.</param>
        /// <returns>Its state; <see cref="IntelligenceCapabilityState.Unknown"/> when not stated.</returns>
        public IntelligenceCapabilityState StateOf(IntelligenceCapability capability)
        {
            return m_states.TryGetValue(capability, out var known) ? known.State : IntelligenceCapabilityState.Unknown;
        }

        /// <summary>
        /// Where a capability's state is known from.
        /// </summary>
        /// <param name="capability">The capability.</param>
        /// <returns>The source; null when not stated.</returns>
        public IntelligenceCapabilitySource? SourceOf(IntelligenceCapability capability)
        {
            return m_states.TryGetValue(capability, out var known) ? known.Source : null;
        }

        /// <summary>
        /// Whether a capability is known to be there.
        /// </summary>
        /// <param name="capability">The capability.</param>
        /// <returns>True only for <see cref="IntelligenceCapabilityState.Supported"/>.</returns>
        public bool Supports(IntelligenceCapability capability)
        {
            return StateOf(capability) == IntelligenceCapabilityState.Supported;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceCapabilities other && m_states.Count == other.m_states.Count &&
                   m_states.All(pair => other.m_states.TryGetValue(pair.Key, out var known) && known == pair.Value);
        }

        /// <inheritdoc />
        public override IntelligenceCapabilities Clone()
        {
            var copy = new IntelligenceCapabilities();
            foreach (var pair in m_states)
                copy.m_states[pair.Key] = pair.Value;

            return copy;
        }

        #endregion
    }
}
