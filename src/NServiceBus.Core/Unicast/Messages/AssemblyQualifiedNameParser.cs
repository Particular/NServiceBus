namespace NServiceBus;

using System;

static class AssemblyQualifiedNameParser
{
    public static ReadOnlySpan<char> GetMessageTypeNameWithoutAssembly(ReadOnlySpan<char> messageTypeIdentifier)
    {
        int lastIndexOf = messageTypeIdentifier.LastIndexOf(']');
        if (lastIndexOf > 0)
        {
            return messageTypeIdentifier[..++lastIndexOf];
        }

        int firstIndexOfComma = messageTypeIdentifier.IndexOf(',');
        if (firstIndexOfComma > 0)
        {
            return messageTypeIdentifier[..firstIndexOfComma];
        }

        return messageTypeIdentifier;
    }

    public static ReadOnlySpan<char> GetAssemblyName(ReadOnlySpan<char> assemblyPart)
    {
        assemblyPart = assemblyPart.TrimStart().TrimStart(',').TrimStart();
        var endOfName = assemblyPart.IndexOf(',');
        return (endOfName < 0 ? assemblyPart : assemblyPart[..endOfName]).TrimEnd();
    }
}