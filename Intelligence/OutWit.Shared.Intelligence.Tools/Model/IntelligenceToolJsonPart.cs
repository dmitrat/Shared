using System.Text.Json;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// A part of a tool's answer that is JSON. The value is held detached from the document it came from, so the part
    /// outlives it.
    /// </summary>
    public sealed class IntelligenceToolJsonPart : IntelligenceToolPart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="value">The value; copied.</param>
        public IntelligenceToolJsonPart(JsonElement value)
        {
            Value = value.ValueKind == JsonValueKind.Undefined ? value : value.Clone();
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolJsonPart other &&
                   (Value.ValueKind == JsonValueKind.Undefined
                       ? other.Value.ValueKind == JsonValueKind.Undefined
                       : other.Value.ValueKind != JsonValueKind.Undefined && IntelligenceToolJson.AreEqual(Value, other.Value));
        }

        /// <inheritdoc />
        public override IntelligenceToolJsonPart Clone()
        {
            return new IntelligenceToolJsonPart(Value);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The value.
        /// </summary>
        public JsonElement Value { get; }

        #endregion
    }
}
