#nullable enable

namespace NServiceBus;

interface ISkipSerialization
{
    bool SkipSerialization { get; set; }
}
