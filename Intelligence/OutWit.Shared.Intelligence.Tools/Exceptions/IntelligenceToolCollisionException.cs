using System;

namespace OutWit.Shared.Intelligence.Tools.Exceptions
{
    /// <summary>
    /// A tool registered under a name a registered tool already has. The registry never lets one tool stand in for
    /// another: the second is refused, and the first stays as it was.
    /// </summary>
    public sealed class IntelligenceToolCollisionException : InvalidOperationException
    {
        #region Constructors

        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="name">The name both claim.</param>
        /// <param name="owner">The owner of the tool refused.</param>
        /// <param name="holder">The owner of the tool that has the name.</param>
        public IntelligenceToolCollisionException(string name, string owner, string holder)
            : base($"the tool '{name}' of {Named(owner)} is refused: {Named(holder)} has a tool of that name")
        {
            Name = name;
            Owner = owner;
            Holder = holder;
        }

        #endregion

        #region Functions

        private static string Named(string owner)
        {
            return string.IsNullOrEmpty(owner) ? "an unnamed owner" : $"'{owner}'";
        }

        #endregion

        #region Properties

        /// <summary>
        /// The name both claim.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The owner of the tool refused.
        /// </summary>
        public string Owner { get; }

        /// <summary>
        /// The owner of the tool that has the name.
        /// </summary>
        public string Holder { get; }

        #endregion
    }
}
