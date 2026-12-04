#nullable enable

namespace NServiceBus.Extensibility;

using System;
using System.Threading.Tasks;
using Pipeline;

public partial class ContextBag
{
    internal Func<IBehaviorContext, Task> Invoker { get; set; }

    internal MessageOperations MessageOperations
    {
        get => Get<MessageOperations>();
        set => Set(value);
    }

    internal IPipelineCache PipelineCache
    {
        get => Get<IPipelineCache>();
        set => Set(value);
    }

    // Stored on the root bag and read there directly, so no child bag walks the parent chain for it.
    internal PipelineMetricTags PipelineMetricTags
    {
        get
        {
            if (root.TryGetLocal(PipelineMetricTagsKey, out PipelineMetricTags? tags))
            {
                return tags;
            }

            tags = new PipelineMetricTags();
            root.Set(PipelineMetricTagsKey, tags);
            return tags;
        }
    }

    static readonly string PipelineMetricTagsKey = typeof(PipelineMetricTags).FullName!;
}
