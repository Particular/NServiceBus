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

    public static ReadOnlySpan<char> GetRegisteredTypeNameWithoutAssembly(ReadOnlySpan<char> typeName)
    {
        var depth = 0;
        for (var i = 0; i < typeName.Length; i++)
        {
            switch (typeName[i])
            {
                case '\\':
                    i++;
                    break;
                case '[':
                    depth++;
                    break;
                case ']':
                    depth--;
                    break;
                case ',' when depth == 0 && i > 0:
                    return typeName[..i];
                default:
                    break;
            }
        }

        return typeName;
    }

    public static ReadOnlySpan<char> GetAssemblyName(ReadOnlySpan<char> assemblyPart)
    {
        assemblyPart = assemblyPart.TrimStart().TrimStart(',').TrimStart();
        var endOfName = assemblyPart.IndexOf(',');
        return (endOfName < 0 ? assemblyPart : assemblyPart[..endOfName]).TrimEnd();
    }
}