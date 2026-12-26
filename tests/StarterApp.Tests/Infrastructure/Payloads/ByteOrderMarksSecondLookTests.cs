using System.Diagnostics;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class ByteOrderMarksSecondLookTests
{
    private const string InAProcessOfItsOwn = "SECOND_LOOK_BYTE_ORDER_MARKS";

    // Each mark is one more call that holds one more copy of the rest: 1 MiB of them took 6 GB and the kernel killed the process. So this reads the body in a process of its own, with little memory, and looks at how that one ended.
    // Anybody can send it: the capture runs before sign-in, on a body of up to 1 MiB.
    [Fact]
    public async Task ABodyOfByteOrderMarks_DoesNotEndTheProcess()
    {
        if (Environment.GetEnvironmentVariable(InAProcessOfItsOwn) is not null)
        {
            PayloadSecretMasker.MaskPayload(new string('\uFEFF', (1 << 20) / 3));
            return;
        }

        var start = new ProcessStartInfo("dotnet", ["exec", typeof(ByteOrderMarksSecondLookTests).Assembly.Location, "-method", $"{typeof(ByteOrderMarksSecondLookTests).FullName}.{nameof(ABodyOfByteOrderMarks_DoesNotEndTheProcess)}"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment[InAProcessOfItsOwn] = "1";
        // 512 MiB, so what goes wrong in it takes no memory from the rest of the machine.
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x20000000";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));

        Assert.True(process.ExitCode == 0, $"It ended with {process.ExitCode}: {string.Concat((await errors + await output).Take(1500))}");
    }
}
