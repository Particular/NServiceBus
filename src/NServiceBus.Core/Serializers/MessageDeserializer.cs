namespace NServiceBus;

using Serialization;

sealed record MessageDeserializer(IMessageSerializer Serializer, bool SupportsZeroLengthMessages);