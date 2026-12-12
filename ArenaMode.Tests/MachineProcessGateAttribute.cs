using System.Reflection;
using Xunit.Sdk;

namespace ArenaMode.Tests;

/// <summary>
/// Takes <see cref="MachineProcessGate"/> around every test of the class or the one test it stands on: alone when a
/// scan of the machine's processes by name decides the outcome (the default), together with others when the test only
/// keeps stand-ins alive. The rules for a gated test are at the gate.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class MachineProcessGateAttribute : BeforeAfterTestAttribute
{
    // xunit makes the attribute objects anew for every test case and runs the rows of a theory one after another.
    private FileStream? _held;

    public MachineProcessGateAttribute(MachineProcessUse use = MachineProcessUse.Scanned)
    {
        Use = use;
    }

    public MachineProcessUse Use { get; }

    public override void Before(MethodInfo methodUnderTest)
    {
        _held = MachineProcessGate.Acquire(Use, (methodUnderTest.DeclaringType?.Name ?? "a test") + "." + methodUnderTest.Name);
    }

    public override void After(MethodInfo methodUnderTest)
    {
        FileStream? held = _held;
        _held = null;
        held?.Dispose();
    }
}
