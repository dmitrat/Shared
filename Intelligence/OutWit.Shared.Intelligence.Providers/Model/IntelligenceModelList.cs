using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// The models a service offers, or why it did not list them: a failure is a result, for a settings page to show.
    /// </summary>
    public sealed class IntelligenceModelList : ModelBase
    {
        #region Functions

        /// <summary>
        /// The models a service listed.
        /// </summary>
        /// <param name="models">The models, in the order to show them.</param>
        /// <returns>The list.</returns>
        public static IntelligenceModelList Of(IReadOnlyList<IntelligenceModelInfo> models)
        {
            return new IntelligenceModelList { Models = models ?? throw new ArgumentNullException(nameof(models)) };
        }

        /// <summary>
        /// A service that did not list its models.
        /// </summary>
        /// <param name="error">Why.</param>
        /// <param name="statusCode">Its HTTP status, when it answered with one.</param>
        /// <returns>The list, of no models.</returns>
        public static IntelligenceModelList Failed(IntelligenceTransportErrorCode error, int? statusCode = null)
        {
            return new IntelligenceModelList { Error = error, StatusCode = statusCode };
        }

        /// <summary>
        /// A service that answered with something that is no list of models: most often it is not the service's address.
        /// </summary>
        /// <returns>The list, of no models.</returns>
        public static IntelligenceModelList Unreadable()
        {
            return new IntelligenceModelList { IsUnreadable = true };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceModelList other && Error == other.Error && StatusCode == other.StatusCode && IsUnreadable == other.IsUnreadable &&
                   Models.Count == other.Models.Count && Models.Zip(other.Models, (one, two) => one.Is(two, tolerance)).All(same => same);
        }

        /// <inheritdoc />
        public override IntelligenceModelList Clone()
        {
            return new IntelligenceModelList { Models = Models.Select(model => model.Clone()).ToList(), Error = Error, StatusCode = StatusCode, IsUnreadable = IsUnreadable };
        }

        #endregion

        #region Properties

        /// <summary>
        /// The models; empty when the service did not list them.
        /// </summary>
        public IReadOnlyList<IntelligenceModelInfo> Models { get; private init; } = [];

        /// <summary>
        /// Why the service did not answer; null when it did.
        /// </summary>
        public IntelligenceTransportErrorCode? Error { get; private init; }

        /// <summary>
        /// The HTTP status of a service that refused, if any.
        /// </summary>
        public int? StatusCode { get; private init; }

        /// <summary>
        /// Whether the service answered with something that is no list of models.
        /// </summary>
        public bool IsUnreadable { get; private init; }

        /// <summary>
        /// Whether the service listed its models: the address, and the key where it wants one, are right.
        /// </summary>
        public bool IsListed => Error is null && !IsUnreadable;

        #endregion
    }
}
