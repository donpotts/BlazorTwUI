using Bunit;
using Microsoft.JSInterop.Infrastructure;

namespace BlazorTwUI.Tests;

// bUnit 1.40 invokes the pre-.NET 11 three-argument spacer callback.
internal sealed class Virtualize11Interop : JSRuntimeInvocationHandler
{
    private const string Prefix = "Blazor._internal.Virtualize.";
    private readonly List<object> _instances = [];

    public Virtualize11Interop() : base(invocation => invocation.Identifier is
        Prefix + "init" or Prefix + "dispose" or Prefix + "refreshObservers" or
        Prefix + "setAnchorMode" or Prefix + "restoreAnchor" or Prefix + "beginProgrammaticScroll" or
        Prefix + "scrollToBottom", false)
    {
        SetVoidResult();
    }

    protected override Task<IJSVoidResult> HandleAsync(JSRuntimeInvocation invocation)
    {
        if (invocation.Identifier == Prefix + "init")
        {
            var instance = Instance(invocation);
            _instances.Add(instance);
            ShowStart(instance);
        }
        else if (invocation.Identifier == Prefix + "dispose")
            _instances.Remove(Instance(invocation));
        return base.HandleAsync(invocation);
    }

    public void ScrollToStart()
    {
        foreach (var instance in _instances.ToArray())
            ShowStart(instance);
    }

    private static object Instance(JSRuntimeInvocation invocation)
    {
        var reference = invocation.Arguments[0] ?? throw new InvalidOperationException("Missing virtualizer reference.");
        return reference.GetType().GetProperty("Value")?.GetValue(reference)
            ?? throw new InvalidOperationException("Missing virtualizer instance.");
    }

    private static void ShowStart(object instance)
    {
        var callback = instance.GetType().GetMethod("OnSpacerBeforeVisible")
            ?? throw new InvalidOperationException("Missing virtualizer spacer callback.");
        callback.Invoke(instance, [0f, 0f, 500f, 0]);
    }
}
