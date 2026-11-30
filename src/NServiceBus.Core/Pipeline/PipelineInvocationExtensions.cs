#nullable enable

namespace NServiceBus;

using System.Threading.Tasks;
using Pipeline;

static class PipelineInvocationExtensions
{
    public static Task InvokePipeline<TContext>(this TContext context) where TContext : IBehaviorContext
    {
        var pipeline = context.Extensions.PipelineCache.Pipeline<TContext>();
        return pipeline.Invoke(context);
    }
}