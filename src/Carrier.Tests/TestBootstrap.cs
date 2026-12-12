using System.Runtime.CompilerServices;

namespace Carrier.Tests
{
    internal static class TestBootstrap
    {
        [ModuleInitializer]
        internal static void InstallVerification() => Carrier.Verification.Verify.Install();
    }
}
