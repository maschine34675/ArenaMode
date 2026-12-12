using System.Reflection;
using Xunit.Sdk;

namespace ArenaMode.Tests;

/// <summary>
/// Takes <see cref="MachineProcessGate"/> around every test of the class it stands on: alone when a scan of the
/// machine's processes by name decides the outcome of one of them (the default), together with others when the tests
/// only keep stand-ins alive. For classes only: a class with one gated test has others that are forgotten, and the
/// attribute on a class and on one of its tests would wait for itself. The rules for a gated class are at the gate.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class MachineProcessGateAttribute : BeforeAfterTestAttribute
{
    // xunit makes the attribute objects anew for every test case and runs the rows of a theory one after another.
    private FileStream? _held;

    public MachineProcessGateAttribute(MachineProcessUse use = MachineProcessUse.Scanned)
    {
        Use = use;
    }

    public MachineProcessUse Use { get; }

    /// <summary>The gate's file. Another one only in the gate's own tests.</summary>
    internal string GatePath { get; set; } = MachineProcessGate.LockPath;

    public override void Before(MethodInfo methodUnderTest)
    {
        _held = MachineProcessGate.Acquire(GatePath, Use, MachineProcessGate.Patience,
            (methodUnderTest.DeclaringType?.Name ?? "a test") + "." + methodUnderTest.Name);
    }

    public override void After(MethodInfo methodUnderTest)
    {
        FileStream? held = _held;
        _held = null;
        held?.Dispose();
    }
}
