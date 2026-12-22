using System.IO.Compression;
using System.Text;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;
using CuttingParametersSerializer = OpenNest.IO.CuttingParametersSerializer;

namespace OpenNest.IO.Tests;

/// <summary>A lead's feed percentage must survive save/reload of the nest and the settings.</summary>
public class LeadFeedPersistenceTests
{
    private static Program LeadProgram(double inFeed, double outFeed)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(1, 0) { Layer = LayerType.Leadin, FeedPercent = inFeed });
        program.Codes.Add(new LinearMove(1, 1));
        program.Codes.Add(new ArcMove(new Vector(2, 2), new Vector(2, 1), RotationType.CW)
        {
            Layer = LayerType.Leadout,
            FeedPercent = outFeed,
        });
        return program;
    }

    private static byte[] Save(Program program)
    {
        var nest = new Nest("feed") { Units = Units.Inches };
        nest.Drawings.Add(new Drawing("feed", program));
        using var stream = new MemoryStream();
        Assert.True(new NestWriter(nest).Write(stream));
        return stream.ToArray();
    }

    private static string AllEntryText(byte[] nest)
    {
        using var zip = new ZipArchive(new MemoryStream(nest), ZipArchiveMode.Read);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(reader.ReadToEnd());
        }
        return text.ToString();
    }

    private static List<Motion> Reload(byte[] nest) =>
        Assert.Single(new NestReader(new MemoryStream(nest)).Read().Drawings)
            .Program.Codes.OfType<Motion>().ToList();

    [Fact]
    public void FullFeedLeads_WriteNoFeedToken()
    {
        Assert.DoesNotContain("FEED", AllEntryText(Save(LeadProgram(100, 100))));
    }

    [Fact]
    public void SlowedLeads_SurviveSaveAndReload()
    {
        var bytes = Save(LeadProgram(60, 42.5));
        Assert.Contains(":LEADIN:FEED60", AllEntryText(bytes));

        var moves = Reload(bytes);

        Assert.Equal(60, Assert.Single(moves, m => m is LinearMove { Layer: LayerType.Leadin }).FeedPercent);
        Assert.Equal(42.5, Assert.Single(moves, m => m is ArcMove { Layer: LayerType.Leadout }).FeedPercent);
        Assert.Equal(100, Assert.Single(moves, m => m is LinearMove { Layer: LayerType.Cut }).FeedPercent);
    }

    [Theory]
    [InlineData("FEEDabc")]
    [InlineData("FEED5")]
    [InlineData("FEED150")]
    [InlineData("FEED")]
    public void UnreadableOrOutOfRangeFeedToken_ReadsAsFull(string token)
    {
        var text = $"G01X1Y0:LEADIN:{token}\nG03X2Y2I2J1:LEADOUT:{token}\n";
        var program = new ProgramReader(new MemoryStream(Encoding.ASCII.GetBytes(text))).Read();

        Assert.All(program.Codes.OfType<Motion>(), m => Assert.Equal(100, m.FeedPercent));
    }

    [Fact]
    public void SettingsRoundTrip_KeepsLeadFeedPercentages()
    {
        var original = new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.25, ApproachAngle = 90, FeedPercent = 60 },
            ExternalLeadOut = new ArcLeadOut { Radius = 0.1, FeedPercent = 35 },
            InternalLeadIn = new ArcLeadIn { Radius = 0.1, FeedPercent = 75 },
            InternalLeadOut = new NoLeadOut(),
        };

        var json = CuttingParametersSerializer.Serialize(original);
        var restored = CuttingParametersSerializer.Deserialize(json);

        Assert.Equal(60, restored.ExternalLeadIn.FeedPercent);
        Assert.Equal(35, restored.ExternalLeadOut.FeedPercent);
        Assert.Equal(75, restored.InternalLeadIn.FeedPercent);
        Assert.Equal(100, restored.InternalLeadOut.FeedPercent);
        Assert.Equal(3, json.Split("\"feedPercent\"").Length - 1);
    }

    [Fact]
    public void SettingsWithoutFeedPercent_ReadAsFull()
    {
        var json = CuttingParametersSerializer.Serialize(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.25, ApproachAngle = 90 },
            ExternalLeadOut = new LineLeadOut { Length = 0.1 },
        });
        Assert.DoesNotContain("feedPercent", json);

        var restored = CuttingParametersSerializer.Deserialize(json);

        Assert.Equal(100, restored.ExternalLeadIn.FeedPercent);
        Assert.Equal(100, restored.ExternalLeadOut.FeedPercent);
    }
}
