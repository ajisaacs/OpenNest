using System;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using ILGPU.Runtime.Cuda;
using ILGPU.Runtime.OpenCL;
using OpenNest.CNC.Thermal;

namespace OpenNest.Gpu;

/// <summary>
/// Runs <see cref="PlateHeatSimulation"/> grids on a graphics card through ILGPU: CUDA on
/// NVIDIA cards, otherwise OpenCL where the driver offers what ILGPU needs. One instance serves
/// every simulation of the process.
/// </summary>
public sealed class GpuHeatAccelerator : IHeatAccelerator, IDisposable
{
    private static readonly Lazy<GpuHeatAccelerator> Shared = new(Create);

    private readonly Context context;

    private GpuHeatAccelerator(Context context, Accelerator accelerator)
    {
        this.context = context;
        Accelerator = accelerator;
        Kernels = new HeatKernels(accelerator);
    }

    /// <summary>
    /// This computer's graphics card, or null when there is none ILGPU can use. The first call
    /// takes a few tenths of a second, so make it off the UI thread.
    /// </summary>
    public static GpuHeatAccelerator Default => Shared.Value;

    /// <summary>
    /// <see cref="Default"/>, started by the first grid that asks for it, so a simulation whose
    /// grids all stay on the processor never waits for the card.
    /// </summary>
    public static IHeatAccelerator OnDemand { get; } = new Deferred();

    public string Name => Accelerator.Name;

    internal Accelerator Accelerator { get; }
    internal HeatKernels Kernels { get; }

    // The device and its stream take one caller at a time.
    internal object Gate { get; } = new();

    public IHeatKernel Create(int columns, int rows, ReadOnlySpan<HeatSample> samples)
    {
        lock (Gate)
        {
            Accelerator.Bind();
            return new GpuHeatKernel(this, columns, rows, samples);
        }
    }

    /// <summary>ILGPU's emulation on the processor, so tests run the kernels without a card.</summary>
    internal static GpuHeatAccelerator Emulated()
    {
        var context = Context.Create(builder => builder.CPU());
        return new GpuHeatAccelerator(context, context.CreateCPUAccelerator(0));
    }

    public void Dispose()
    {
        Accelerator.Dispose();
        context.Dispose();
    }

    private sealed class Deferred : IHeatAccelerator
    {
        public string Name => Default?.Name;

        public IHeatKernel Create(int columns, int rows, ReadOnlySpan<HeatSample> samples) =>
            Default?.Create(columns, rows, samples);
    }

    private static GpuHeatAccelerator Create()
    {
        Context context = null;
        try
        {
            context = Context.Create(builder => builder.Cuda().OpenCL());
            Accelerator accelerator = context.GetCudaDevices().Count > 0 ? context.CreateCudaAccelerator(0)
                : context.GetCLDevices().Count > 0 ? context.CreateCLAccelerator(0)
                : null;
            if (accelerator != null)
                return new GpuHeatAccelerator(context, accelerator);
        }
        catch (Exception)
        {
            // A missing or broken driver only means there is no card to use.
        }
        context?.Dispose();
        return null;
    }
}
