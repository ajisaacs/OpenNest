using System.Globalization;
using System.Text.Json;
using OpenNest.CNC;
using OpenNest.CNC.Thermal;
using OpenNest.Geometry;
using OpenNest.IO;
using Xunit.Abstractions;

namespace OpenNest.Tests.CNC;

/// <summary>
/// Fits <see cref="ThermalParameters.AbsorbedPower"/>, <see cref="ThermalParameters.SurfaceCoefficient"/>
/// and <see cref="ThermalParameters.ContactCoefficient"/> to FLIR ONE recordings of real cuts.
/// Opt-in: set OPENNEST_HEAT_CALIBRATION to one or more calibration files ("a.json;b.json"),
/// fitted together. OPENNEST_HEAT_SURFACE and OPENNEST_HEAT_CONTACT override the coefficients
/// searched ("5,10,20"). See docs/heat-calibration.md.
/// </summary>
[Trait("Category", "HeatCalibration")]
public class HeatCalibrationTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void HeatCalibration_Fit()
    {
        var files = Environment.GetEnvironmentVariable("OPENNEST_HEAT_CALIBRATION");
        Skip.If(string.IsNullOrWhiteSpace(files), "Set OPENNEST_HEAT_CALIBRATION to fit the heat model to recordings.");
        var runs = files!.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => HeatCalibrationRun.Load(f.Trim())).ToList();
        foreach (var run in runs)
            Write(run.Describe());

        var surfaces = Numbers("OPENNEST_HEAT_SURFACE", "5,10,15,20,30,45");
        var contacts = runs.Any(run => run.Plate.SupportBed != null)
            ? Numbers("OPENNEST_HEAT_CONTACT", "0,50,100,200,400,800,1600")
            : [0.0];
        var fits = Fit(runs, surfaces, contacts);

        Write("Surface W/m2K | Contact W/m2K | Absorbed W | RMS C | Bias C | Samples");
        foreach (var fit in fits.OrderBy(f => f.Rms))
            Write(fit.ToString());
        var best = fits.MinBy(f => f.Rms)!;
        Write($"Best: {best}");
        foreach (var run in runs)
            foreach (var line in run.Residuals(best))
                Write(line);

        Assert.True(best.Samples > 0, "No probe sample fell inside the fitted window.");
        Assert.True(double.IsFinite(best.Rms));
    }

    [Fact]
    public void Fit_RecoversThePowerAndSurfaceLossARecordingWasMadeWith()
    {
        // A 6 in square cut from a 24 in sheet, "recorded" from the model itself at 1500 W and
        // 20 W/m²·K: four probes on the skeleton around it for two minutes after the cut.
        var plate = new Plate(24, 24);
        plate.Parts.Add(new Part(new Drawing("square", Square(6)), new Vector(4, 4)));
        var nest = new Nest("synthetic") { Thickness = 0.25, Units = Units.Inches };
        nest.Plates.Add(plate);
        var cut = new CutParameters
        {
            Feedrate = 100,
            RapidTravelRate = 600,
            PierceTime = TimeSpan.FromSeconds(1),
            Units = Units.Inches,
        };
        var truth = new ThermalParameters
        {
            Material = ThermalMaterial.MildSteel,
            Thickness = 0.25,
            Units = Units.Inches,
            AbsorbedPower = 1500,
            SurfaceCoefficient = 20,
        };
        var probes = new[]
        {
            new HeatProbe("left", 10, 10, new Vector(3.5, 7)),
            new HeatProbe("right", 20, 10, new Vector(10.5, 7)),
            new HeatProbe("top", 30, 10, new Vector(7, 10.5)),
            new HeatProbe("far", 40, 10, new Vector(20, 20)),
        };
        const double ambient = 20, baseline = 1000, cutEnd = 2000;
        var recording = HeatRecording.Synthetic(ambient);
        for (var t = baseline - 10; t <= baseline; t++)
            recording.Frames.Add(recording.Frame(t, ambient, []));
        var heat = new PlateHeatSimulation(plate, CutSimulation.Build(plate, cut), truth);
        for (var dt = 0.0; dt <= 120; dt += 2)
        {
            heat.RunToEnd(TimeSpan.FromSeconds(dt));
            var temperatures = heat.Temperatures.ToArray();
            recording.Frames.Add(recording.Frame(cutEnd + dt, ambient,
                probes.Select(p => (p, ambient + temperatures[heat.CellAt(p.Plate)])).ToArray()));
        }
        recording.AddMark("baseline", baseline);
        recording.AddMark("cut end", cutEnd);

        var run = HeatCalibrationRun.Create("synthetic", nest, 1, cut, recording, probes,
            new HeatCalibrationMarks("cut end", "baseline"), emissivity: 1, interval: 2, maxCelsius: 1000);
        var fits = Fit([run], [10, 20, 40], [0]);
        var best = fits.MinBy(f => f.Rms)!;

        Assert.Equal(20, best.Surface);
        Assert.Equal(1500, best.Power, 1500 * 0.02);
        Assert.True(best.Rms < 0.5, $"RMS {best.Rms:0.00} C");
        Assert.True(fits.Where(f => f.Surface != 20).All(f => f.Rms > 2 * best.Rms));
    }

    private static Program Square(double size)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, size));
        program.Codes.Add(new LinearMove(size, size));
        program.Codes.Add(new LinearMove(size, 0));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    /// <summary>Every pair of coefficients with the absorbed power that fits it best.</summary>
    internal static List<HeatCalibrationFit> Fit(IReadOnlyList<HeatCalibrationRun> runs, double[] surfaces, double[] contacts)
    {
        var basePower = new ThermalParameters().AbsorbedPower;
        var fits = new List<HeatCalibrationFit>();
        foreach (var surface in surfaces)
            foreach (var contact in contacts)
            {
                var pairs = runs.SelectMany(run => run.Pairs(surface, contact, basePower)).ToList();
                fits.Add(HeatCalibrationFit.Of(surface, contact, basePower, pairs));
            }
        return fits;
    }

    private void Write(string line)
    {
        output.WriteLine(line);
        Console.WriteLine(line);
    }

    private static double[] Numbers(string variable, string fallback) =>
        (Environment.GetEnvironmentVariable(variable) ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>A measured rise beside the model's rise at the default absorbed power.</summary>
internal readonly record struct HeatCalibrationPair(string Probe, double Seconds, double Measured, double Modeled);

internal sealed record HeatCalibrationFit(double Surface, double Contact, double Power, double Rms, double Bias, int Samples)
{
    /// <summary>
    /// The model is linear in the absorbed power, so the best power for a pair of coefficients is
    /// the least-squares scale of the modeled rises onto the measured ones.
    /// </summary>
    public static HeatCalibrationFit Of(double surface, double contact, double basePower, IReadOnlyList<HeatCalibrationPair> pairs)
    {
        var dot = pairs.Sum(p => p.Measured * p.Modeled);
        var square = pairs.Sum(p => p.Modeled * p.Modeled);
        var scale = square > 0 ? dot / square : double.NaN;
        var residuals = pairs.Select(p => p.Measured - scale * p.Modeled).ToArray();
        var rms = residuals.Length == 0 ? double.NaN : System.Math.Sqrt(residuals.Sum(r => r * r) / residuals.Length);
        var bias = residuals.Length == 0 ? double.NaN : residuals.Average();
        return new(surface, contact, scale * basePower, rms, bias, pairs.Count) { Scale = scale };
    }

    public double Scale { get; init; }

    public override string ToString() => FormattableString.Invariant(
        $"{Surface,13:0.#} | {Contact,13:0.#} | {Power,10:0} | {Rms,5:0.00} | {Bias,6:0.00} | {Samples}");
}

/// <summary>
/// One recorded cut: the nest and plate that were cut, the logger's session and the probes
/// tying camera pixels to plate points. Paths are relative to the calibration file.
/// </summary>
internal sealed class HeatCalibrationRun
{
    private const double BaselineSeconds = 10;

    private HeatCalibrationRun() { }

    public string Name { get; private init; } = "";
    public Nest Nest { get; private init; } = null!;
    public Plate Plate { get; private init; } = null!;
    public CutSimulation Simulation { get; private init; } = null!;
    public HeatRecording Recording { get; private init; } = null!;
    public double CutEnd { get; private init; }
    public double? CutStart { get; private init; }
    public double From { get; private init; }
    public double To { get; private init; }
    public double Interval { get; private init; }
    public double Emissivity { get; private init; }
    public double MaxCelsius { get; private init; }
    public IReadOnlyList<HeatProbe> Probes { get; private init; } = [];

    /// <summary>Each probe's apparent temperature over the seconds before the baseline mark.</summary>
    public IReadOnlyDictionary<string, double> Baselines { get; private init; } = new Dictionary<string, double>();

    /// <summary>Reads a calibration file (see docs/heat-calibration.md).</summary>
    public static HeatCalibrationRun Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string Resolve(string name) => Path.GetFullPath(Path.Combine(folder, root.GetProperty(name).GetString()!));
        double? Number(string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
        string? Text(string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        Nest nest;
        using (var stream = File.OpenRead(Resolve("nest")))
            nest = new NestReader(stream).Read();
        var cut = CutParameters.Default;
        cut.Units = nest.Units;
        cut.Feedrate = Number("feedrate") ?? cut.Feedrate;
        cut.HoleFeedrate = Number("holeFeedrate") ?? cut.HoleFeedrate;
        cut.RapidTravelRate = Number("rapidRate") ?? cut.RapidTravelRate;
        if (Number("pierceSeconds") is { } pierce)
            cut.PierceTime = TimeSpan.FromSeconds(pierce);
        var probes = root.GetProperty("probes").EnumerateArray().Select(probe => new HeatProbe(
            probe.GetProperty("name").GetString()!,
            probe.GetProperty("pixel")[0].GetInt32(), probe.GetProperty("pixel")[1].GetInt32(),
            new Vector(probe.GetProperty("plate")[0].GetDouble(), probe.GetProperty("plate")[1].GetDouble()))).ToList();

        return Create(Path.GetFileNameWithoutExtension(path), nest, (int)(Number("plate") ?? 1), cut,
            HeatRecording.Load(Resolve("recording")), probes, new HeatCalibrationMarks(
                Text("cutEnd") ?? "cut end", Text("baseline") ?? "baseline", Text("cutStart"), Text("from"), Text("to")),
            Number("emissivity") ?? 0.95, Number("interval") ?? 5, Number("maxCelsius") ?? 115);
    }

    /// <param name="number">1-based plate number.</param>
    public static HeatCalibrationRun Create(string name, Nest nest, int number, CutParameters cut,
        HeatRecording recording, IReadOnlyList<HeatProbe> probes, HeatCalibrationMarks marks,
        double emissivity, double interval, double maxCelsius)
    {
        Assert.NotEmpty(probes);
        var plate = nest.Plates[number - 1];
        var cutEnd = recording.Mark(marks.CutEnd);
        var baseline = recording.Mark(marks.Baseline);

        // Reflected radiation is taken as the scene at the baseline, seen at emissivity 1.
        var before = recording.Frames.Where(f => f.Time >= baseline - BaselineSeconds && f.Time <= baseline).ToList();
        Assert.True(before.Count > 0, $"{name}: no frames in the {BaselineSeconds} s before the baseline mark.");
        var reflected = probes.Average(p => before.Average(f => recording.Celsius(p.Raw(f), 1, 20)));
        recording.Reflected = reflected;
        var baselines = probes.ToDictionary(p => p.Name,
            p => before.Average(f => recording.Celsius(p.Raw(f), emissivity, reflected)));

        return new HeatCalibrationRun
        {
            Name = name,
            Nest = nest,
            Plate = plate,
            Simulation = CutSimulation.Build(plate, cut),
            Recording = recording,
            CutEnd = cutEnd,
            CutStart = marks.CutStart is { } start ? recording.Mark(start) : recording.TryMark("cut start"),
            From = marks.From is { } from ? recording.Mark(from) : cutEnd,
            To = marks.To is { } to ? recording.Mark(to) : recording.Frames[^1].Time,
            Interval = interval,
            Emissivity = emissivity,
            MaxCelsius = maxCelsius,
            Probes = probes,
            Baselines = baselines,
        };
    }

    public string Describe()
    {
        var modeled = Simulation.TotalTime.TotalSeconds;
        var timing = CutStart is { } start
            ? FormattableString.Invariant($", recorded cut {CutEnd - start:0} s vs modeled {modeled:0} s ({(CutEnd - start) / modeled - 1:+0%;-0%})")
            : FormattableString.Invariant($", modeled cut {modeled:0} s (mark \"cut start\" to compare)");
        return FormattableString.Invariant(
            $"{Name}: plate of {Plate.Parts.Count} parts, {Nest.Thickness} {Nest.Units}, ")
            + $"{ThermalMaterial.ForName($"{Nest.Material?.Name} {Nest.Material?.Grade}").Name}, "
            + (Plate.SupportBed != null ? "on its support bed" : "no support bed")
            + timing
            + FormattableString.Invariant($", {Probes.Count} probes, ambient {Recording.Reflected:0.0} C, emissivity {Emissivity}");
    }

    /// <summary>
    /// Every probe's measured and modeled rise, sampled each <see cref="Interval"/> between the
    /// from and to marks. A frame's model time is its time after the recorded cut end added to
    /// the modeled cut's end. Readings over <see cref="MaxCelsius"/> (near the camera's limit)
    /// and probes on cells whose slug fell away are left out.
    /// </summary>
    public IEnumerable<HeatCalibrationPair> Pairs(double surface, double contact, double power)
    {
        var heat = new PlateHeatSimulation(Plate, Simulation, Parameters(surface, contact, power));
        var cells = Probes.Select(p => heat.CellAt(p.Plate)).ToArray();
        var end = Simulation.TotalTime.TotalSeconds;
        var next = double.NegativeInfinity;
        foreach (var frame in Recording.Frames)
        {
            if (frame.Time < From || frame.Time > To || frame.Time < next)
                continue;
            next = frame.Time + Interval;
            var seconds = end + frame.Time - CutEnd;
            if (seconds < 0)
                continue;
            heat.AdvanceTo(TimeSpan.FromSeconds(seconds));
            var modeled = cells.Select(cell => cell < 0 ? 0f : heat.Temperatures[cell]).ToArray();
            for (var i = 0; i < Probes.Count; i++)
            {
                var probe = Probes[i];
                if (cells[i] < 0 || heat.IsRemoved(cells[i]))
                    continue;
                var celsius = Recording.Celsius(probe.Raw(frame), Emissivity, Recording.Reflected);
                if (!double.IsFinite(celsius) || celsius > MaxCelsius)
                    continue;
                yield return new HeatCalibrationPair(probe.Name, frame.Time - CutEnd,
                    celsius - Baselines[probe.Name], modeled[i]);
            }
        }
    }

    /// <summary>Each probe's mean and largest miss under <paramref name="fit"/>.</summary>
    public IEnumerable<string> Residuals(HeatCalibrationFit fit)
    {
        var pairs = Pairs(fit.Surface, fit.Contact, new ThermalParameters().AbsorbedPower).ToList();
        foreach (var group in pairs.GroupBy(p => p.Probe))
        {
            var misses = group.Select(p => p.Measured - fit.Scale * p.Modeled).ToArray();
            var first = group.First();
            var last = group.Last();
            yield return FormattableString.Invariant(
                $"  {Name} {group.Key}: {misses.Length} samples, mean miss {misses.Average():+0.0;-0.0} C, worst {misses.MaxBy(System.Math.Abs):+0.0;-0.0} C; ")
                + FormattableString.Invariant(
                    $"at +{first.Seconds:0} s measured {first.Measured:0.0} modeled {fit.Scale * first.Modeled:0.0}, at +{last.Seconds:0} s {last.Measured:0.0} vs {fit.Scale * last.Modeled:0.0}");
        }
    }

    private ThermalParameters Parameters(double surface, double contact, double power) => new()
    {
        Material = ThermalMaterial.ForName($"{Nest.Material?.Name} {Nest.Material?.Grade}"),
        Thickness = Nest.Thickness,
        Units = Nest.Units,
        SupportBed = Plate.SupportBed,
        AbsorbedPower = power,
        SurfaceCoefficient = surface,
        ContactCoefficient = contact,
    };
}

/// <summary>Labels of the recording's marks a run uses; null takes the default.</summary>
internal sealed record HeatCalibrationMarks(string CutEnd, string Baseline, string? CutStart = null,
    string? From = null, string? To = null);

/// <summary>A camera pixel (from the top-left) over a plate point in the nest's units.</summary>
internal sealed record HeatProbe(string Name, int PixelX, int PixelY, Vector Plate)
{
    /// <summary>The mean raw count over the 3x3 pixels around the probe.</summary>
    public double Raw(HeatFrame frame)
    {
        double sum = 0;
        var count = 0;
        for (var y = System.Math.Max(0, PixelY - 1); y <= System.Math.Min(frame.Height - 1, PixelY + 1); y++)
            for (var x = System.Math.Max(0, PixelX - 1); x <= System.Math.Min(frame.Width - 1, PixelX + 1); x++)
            {
                sum += frame.Pixels[y * frame.Width + x];
                count++;
            }
        return sum / count;
    }
}

internal sealed record HeatFrame(double Time, int Width, int Height, ushort[] Pixels);

/// <summary>A session written by scripts/flir-heat-logger (format 1).</summary>
internal sealed class HeatRecording
{
    private const int HeaderBytes = 12; // float64 unix time, float32 shutter K

    private double r1, b, f, o, r2, rawScale;
    private readonly Dictionary<string, double> marks = new(StringComparer.OrdinalIgnoreCase);

    public List<HeatFrame> Frames { get; } = new();
    public double Reflected { get; set; } = 20;

    public static HeatRecording Load(string folder)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "session.json")));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("format").GetInt32());
        var width = root.GetProperty("width").GetInt32();
        var height = root.GetProperty("height").GetInt32();
        var planck = root.GetProperty("planck");
        var recording = new HeatRecording
        {
            r1 = planck.GetProperty("R1").GetDouble(),
            b = planck.GetProperty("B").GetDouble(),
            f = planck.GetProperty("F").GetDouble(),
            o = planck.GetProperty("O").GetDouble(),
            r2 = planck.GetProperty("R2").GetDouble(),
            rawScale = planck.GetProperty("rawScale").GetDouble(),
        };
        foreach (var mark in root.GetProperty("marks").EnumerateArray())
            recording.marks[mark.GetProperty("label").GetString()!.Trim()] = mark.GetProperty("time").GetDouble();

        var bytes = File.ReadAllBytes(Path.Combine(folder, "frames.bin"));
        var size = HeaderBytes + width * height * 2;
        for (var offset = 0; offset + size <= bytes.Length; offset += size)
        {
            var pixels = new ushort[width * height];
            Buffer.BlockCopy(bytes, offset + HeaderBytes, pixels, 0, pixels.Length * 2);
            if (!BitConverter.IsLittleEndian)
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = (ushort)((pixels[i] >> 8) | (pixels[i] << 8));
            var time = BitConverter.ToDouble(BitConverter.IsLittleEndian
                ? bytes.AsSpan(offset, 8) : bytes.AsSpan(offset, 8).ToArray().Reverse().ToArray());
            recording.Frames.Add(new HeatFrame(time, width, height, pixels));
        }
        Assert.True(recording.Frames.Count > 0, $"{folder} holds no frames.");
        return recording;
    }

    /// <summary>An empty 160x120 recording with the logger's Planck constants, for tests.</summary>
    public static HeatRecording Synthetic(double reflected) => new()
    {
        r1 = 16528.178,
        b = 1427.5,
        f = 1.0,
        o = -1307.0,
        r2 = 0.012258549,
        rawScale = 4,
        Reflected = reflected,
    };

    /// <summary>A frame at <paramref name="ambient"/> with each probe's 3x3 pixels at its temperature (emissivity 1).</summary>
    public HeatFrame Frame(double time, double ambient, (HeatProbe Probe, double Celsius)[] probes)
    {
        const int width = 160, height = 120;
        var pixels = new ushort[width * height];
        Array.Fill(pixels, Raw(ambient));
        foreach (var (probe, celsius) in probes)
            for (var y = probe.PixelY - 1; y <= probe.PixelY + 1; y++)
                for (var x = probe.PixelX - 1; x <= probe.PixelX + 1; x++)
                    pixels[y * width + x] = Raw(celsius);
        return new HeatFrame(time, width, height, pixels);
    }

    public void AddMark(string label, double time) => marks[label] = time;

    // The raw count that reads as this temperature at emissivity 1.
    private ushort Raw(double celsius) =>
        (ushort)System.Math.Round((r1 / (r2 * (System.Math.Exp(b / (celsius + 273.15)) - f)) - o) / rawScale);

    public double Mark(string label) =>
        TryMark(label) ?? throw new InvalidOperationException(
            $"The recording has no mark \"{label}\"; it has: {string.Join(", ", marks.Keys)}.");

    public double? TryMark(string label) => marks.TryGetValue(label.Trim(), out var time) ? time : null;

    /// <summary>
    /// The FLIR ONE's raw count as °C: the Planck curve, corrected for emissivity against the
    /// reflected temperature, as the logger converts it.
    /// </summary>
    public double Celsius(double raw, double emissivity, double reflectedCelsius)
    {
        var signal = raw * rawScale;
        if (emissivity < 1)
        {
            var reflected = r1 / (r2 * (System.Math.Exp(b / (reflectedCelsius + 273.15)) - f)) - o;
            signal = (signal - (1 - emissivity) * reflected) / emissivity;
        }
        var value = r1 / (r2 * (signal + o)) + f;
        return signal + o > 0 && value > 0 ? b / System.Math.Log(value) - 273.15 : double.NaN;
    }
}
