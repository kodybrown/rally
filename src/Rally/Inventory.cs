using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Rally;

internal sealed record Gpu( string Name, int MemoryMiB );

internal sealed partial record Inventory( string Os, string Architecture, string? Processor,
  int LogicalProcessors, long? MemoryMiB, Gpu[]? NvidiaGpus ) {

  public static async Task<Inventory> DiscoverAsync( CancellationToken cancellation ) {
    string? processor = null;
    long? memory = null;
    if (OperatingSystem.IsWindows()) {
      processor = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
        "ProcessorNameString", null) as string;
      var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
      if (GlobalMemoryStatusEx(ref status))
        memory = (long)(status.TotalPhysical / 1048576);
    } else if (OperatingSystem.IsLinux()) {
      if (File.Exists("/proc/cpuinfo"))
        processor = File.ReadLines("/proc/cpuinfo").FirstOrDefault(line => line.StartsWith("model name"))?.Split(':', 2).Last();
      if (File.Exists("/proc/meminfo")) {
        var line = File.ReadLines("/proc/meminfo").FirstOrDefault(value => value.StartsWith("MemTotal:"));
        if (long.TryParse(line?.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1), out var kib))
          memory = kib / 1024;
      }
    }
    return new(RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString(),
      processor?.Trim(), Environment.ProcessorCount, memory, await ReadNvidiaAsync(cancellation));
  }

  private static async Task<Gpu[]?> ReadNvidiaAsync( CancellationToken cancellation ) {
    var path = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe") : "/usr/bin/nvidia-smi";
    if (!File.Exists(path))
      return null;
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    timeout.CancelAfter(TimeSpan.FromSeconds(5));
    using var process = new Process {
      StartInfo = new(path) {
        ArgumentList = { "--query-gpu=name,memory.total", "--format=csv,noheader,nounits" },
        UseShellExecute = false,
        RedirectStandardOutput = true,
        CreateNoWindow = true
      }
    };
    try {
      process.Start();
      var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
      await process.WaitForExitAsync(timeout.Token);
      if (process.ExitCode != 0)
        return null;
      var gpus = new List<Gpu>();
      foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
        int separator = line.LastIndexOf(',');
        if (separator > 0 && int.TryParse(line[(separator + 1)..], out int memory))
          gpus.Add(new(line[..separator].Trim(), memory));
      }
      return gpus.ToArray();
    } catch (OperationCanceledException) {
      if (!process.HasExited)
        process.Kill();
      cancellation.ThrowIfCancellationRequested();
      return null;
    } catch (System.ComponentModel.Win32Exception) {
      return null;
    }
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct MemoryStatus {
    public uint Length, Load;
    public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
  }

  [LibraryImport("kernel32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool GlobalMemoryStatusEx( ref MemoryStatus status );
}
