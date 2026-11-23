using System.Runtime.CompilerServices;

namespace TranslatorProxy.Tests;

static class TestEnvironment
{
    [ModuleInitializer]
    internal static void IsolateFromRealSecrets() =>
        Environment.SetEnvironmentVariable("Robot__KeyFile", Path.Combine(Path.GetTempPath(), "no-robot-key-for-tests.txt"));
}
