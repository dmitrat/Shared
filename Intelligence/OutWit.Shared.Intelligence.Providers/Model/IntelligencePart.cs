using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// One part of a message, in the order the message has them: text, an image, a tool call or a tool's answer.
    /// </summary>
    public abstract class IntelligencePart : ModelBase
    {
    }
}
