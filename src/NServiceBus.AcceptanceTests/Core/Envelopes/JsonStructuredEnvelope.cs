namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text.Json;
using NServiceBus.Extensibility;
using NServiceBus.Features;
using NServiceBus.Transport;

// A small JSON structured envelope with CloudEvents attribute names. It exists to drive the wrapper seam, not to implement CloudEvents.
public static class JsonStructuredEnvelope
{
    public const string ContentType = "application/cloudevents+json";

    // Header that the handler sets from the options attribute, so that receivers can assert which rule chose the format.
    public const string OptionsHeader = "Test.EnvelopeOptions";

    // With this option, the wrapper also keeps traceparent as a transport header.
    public const string KeepTraceParentOption = "keep-traceparent";

    public class Wrapper : IEnvelopeWrapper
    {
        public WrappedEnvelope WrapEnvelope(TransportOperation operation, string options, ContextBag extensions)
        {
            var headers = operation.Message.Headers;
            var envelopeHeaders = new Dictionary<string, string>
            {
                [Headers.ContentType] = ContentType
            };

            var hasTraceParent = headers.TryGetValue(Headers.DiagnosticsTraceParent, out var traceParent);
            if (options == KeepTraceParentOption && hasTraceParent)
            {
                envelopeHeaders[Headers.DiagnosticsTraceParent] = traceParent;
            }

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("specversion", "1.0");
                writer.WriteString("id", operation.Message.MessageId);
                writer.WriteString("source", "/nservicebus/acceptance-tests");
                writer.WriteString("type", headers[Headers.EnclosedMessageTypes].Split(';')[0]);
                if (headers.TryGetValue(Headers.TimeSent, out var timeSent))
                {
                    writer.WriteString("time", timeSent);
                }
                writer.WriteString("datacontenttype", headers[Headers.ContentType]);
                writer.WriteString("options", options);
                if (headers.TryGetValue(Headers.ReplyToAddress, out var replyTo))
                {
                    writer.WriteString("replyto", replyTo);
                }
                if (hasTraceParent)
                {
                    writer.WriteString("traceparent", traceParent);
                }
                writer.WritePropertyName("data");
                writer.WriteRawValue(operation.Message.Body.Span, skipInputValidation: true);
                writer.WriteEndObject();
            }

            return new WrappedEnvelope(envelopeHeaders, buffer.WrittenMemory);
        }
    }

    public class Handler : IEnvelopeHandler
    {
        public Dictionary<string, string> UnwrapEnvelope(string nativeMessageId, IDictionary<string, string> incomingHeaders, ReadOnlySpan<byte> incomingBody, ContextBag extensions, IBufferWriter<byte> bodyWriter)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(incomingBody.ToArray());
            }
            catch (JsonException)
            {
                return null;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("specversion", out _))
                {
                    return null;
                }

                var headers = new Dictionary<string, string>(incomingHeaders)
                {
                    [Headers.MessageId] = root.GetProperty("id").GetString(),
                    [Headers.EnclosedMessageTypes] = root.GetProperty("type").GetString(),
                    [Headers.ContentType] = root.GetProperty("datacontenttype").GetString(),
                    [OptionsHeader] = root.GetProperty("options").GetString()
                };

                if (root.TryGetProperty("time", out var time))
                {
                    headers[Headers.TimeSent] = time.GetString();
                }

                if (root.TryGetProperty("traceparent", out var traceParent))
                {
                    headers[Headers.DiagnosticsTraceParent] = traceParent.GetString();
                }

                if (root.TryGetProperty("replyto", out var replyTo))
                {
                    headers[Headers.ReplyToAddress] = replyTo.GetString();
                }

                using (var writer = new Utf8JsonWriter(bodyWriter))
                {
                    root.GetProperty("data").WriteTo(writer);
                }

                extensions.Set(EnvelopeFormat.ContextBagKey, EnvelopeFormat.Create<Wrapper>(root.GetProperty("options").GetString()));
                return headers;
            }
        }
    }

    public class EnvelopeFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context)
        {
            context.AddEnvelopeWrapper<Wrapper>();
            context.AddEnvelopeHandler<Handler>();
        }
    }

    // Unwraps incoming envelopes without registering a wrapper, like a receive-only envelope package.
    public class HandlerOnlyFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeHandler<Handler>();
    }
}