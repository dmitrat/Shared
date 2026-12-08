using System;
using OutWit.Shared.Intelligence.Providers.Model;

namespace OutWit.Shared.Intelligence.Providers.Exceptions
{
    /// <summary>
    /// A request that asks of an endpoint what it cannot do (an image in a tool's answer, a final schema with tools):
    /// refused before anything is sent, never quietly turned into something else.
    /// </summary>
    public sealed class IntelligenceCapabilityException : Exception
    {
        #region Constructors

        /// <summary>
        /// Creates the refusal.
        /// </summary>
        /// <param name="label">The request's label, or null.</param>
        /// <param name="capability">What the endpoint cannot do.</param>
        public IntelligenceCapabilityException(string? label, IntelligenceCapability capability)
            : base($"The endpoint cannot do what the request asks: {capability}.")
        {
            Label = label;
            Capability = capability;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The label of the request refused.
        /// </summary>
        public string? Label { get; }

        /// <summary>
        /// What the endpoint cannot do.
        /// </summary>
        public IntelligenceCapability Capability { get; }

        #endregion
    }
}
