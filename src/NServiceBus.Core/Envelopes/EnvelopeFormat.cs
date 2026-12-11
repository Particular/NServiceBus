#nullable enable

namespace NServiceBus;

/// <summary>
/// Identifies an envelope format by the envelope wrapper that writes it, and by the options of that wrapper.
/// </summary>
public static class EnvelopeFormat
{
    /// <summary>
    /// The transport <c>ContextBag</c> key under which an envelope handler records the format it unwrapped. A reply uses that format unless its options choose another.
    /// </summary>
    public const string ContextBagKey = "NServiceBus.EnvelopeFormat";

    /// <summary>
    /// Creates the format that <typeparamref name="TWrapper"/> writes with <paramref name="options"/>.
    /// </summary>
    public static string Create<TWrapper>(string options = "") where TWrapper : IEnvelopeWrapper =>
        Create(typeof(TWrapper).FullName!, options);

    internal static string Create(string wrapperName, string options) => $"{wrapperName}|{options}";

    internal static (string WrapperName, string Options) Parse(string format)
    {
        var separator = format.IndexOf('|');
        return separator < 0 ? (format, "") : (format[..separator], format[(separator + 1)..]);
    }
}