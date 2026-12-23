#nullable enable
namespace NServiceBus;

using System;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using FastExpressionCompiler;
using Sagas;
using Support;

sealed class ExpressionBasedMessagePropertyAccessor<TMessage> : MessagePropertyAccessor<TMessage>
{
    public ExpressionBasedMessagePropertyAccessor(Expression<Func<TMessage, object?>> propertyExpression) =>
        propertyAccessor = Compile(propertyExpression);

    readonly Func<TMessage, object?> propertyAccessor;

    static Func<TMessage, object?> Compile(Expression<Func<TMessage, object?>> propertyExpression)
    {
        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            if (RuntimeFeature.IsDynamicCodeSupported)
            {
                return propertyExpression.CompileFast();
            }
        }

        return propertyExpression.Compile();
    }

    protected override object? AccessFrom(TMessage message) => propertyAccessor(message);
}