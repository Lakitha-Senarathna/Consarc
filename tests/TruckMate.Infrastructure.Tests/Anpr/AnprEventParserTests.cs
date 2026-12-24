using System.Diagnostics;
using System.Text;
using FluentAssertions;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

public sealed class AnprEventParserTests
{
    [Fact]
    public void ValidAnprXml_YieldsThePlate()
    {
        var result = AnprEventParser.Parse(AnprTestData.AnprXml("ABC1234", withNamespace: false), "application/xml");

        result.Kind.Should().Be(AnprParseKind.Plate);
        result.Plate.Should().Be("ABC1234");
        result.Confidence.Should().Be(95);
    }

    [Fact]
    public void NamespacedHikvisionXml_YieldsThePlate()
    {
        var result = AnprEventParser.Parse(AnprTestData.AnprXml("WP-1234", withNamespace: true), "application/xml; charset=\"UTF-8\"");

        result.Kind.Should().Be(AnprParseKind.Plate);
        result.Plate.Should().Be("WP-1234", "hyphens are part of the registration and must survive");
    }

    [Fact]
    public void PrefixedNamespace_YieldsThePlate()
    {
        var xml = Encoding.UTF8.GetBytes(
            "<h:EventNotificationAlert xmlns:h=\"http://www.isapi.org/ver20/XMLSchema\"><h:eventType>ANPR</h:eventType>" +
            "<h:eventState>active</h:eventState><h:ANPR><h:licensePlate>cab 4455</h:licensePlate></h:ANPR></h:EventNotificationAlert>");

        var result = AnprEventParser.Parse(xml);

        result.Kind.Should().Be(AnprParseKind.Plate);
        result.Plate.Should().Be("CAB 4455");
    }

    [Fact]
    public void JsonEvent_YieldsThePlate()
    {
        var result = AnprEventParser.Parse(AnprTestData.AnprJson("ab-9876", 88), "application/json");

        result.Kind.Should().Be(AnprParseKind.Plate);
        result.Plate.Should().Be("AB-9876");
        result.Confidence.Should().Be(88);
    }

    [Fact]
    public void JsonEvent_WrappedInEventNotificationAlert_YieldsThePlate()
    {
        var json = Encoding.UTF8.GetBytes(
            "{\"EventNotificationAlert\":{\"eventType\":\"ANPR\",\"ANPR\":{\"licensePlate\":\"NB 1234\"}}}");

        AnprEventParser.Parse(json).Plate.Should().Be("NB 1234");
    }

    [Fact]
    public void FormatIsSniffed_WhenContentTypeIsMissing()
    {
        AnprEventParser.Parse(AnprTestData.AnprJson("XY-1111")).Kind.Should().Be(AnprParseKind.Plate);
        AnprEventParser.Parse(AnprTestData.AnprXml("XY-2222")).Kind.Should().Be(AnprParseKind.Plate);
    }

    [Fact]
    public void Heartbeat_IsRecognisedAndNeverAPlate()
    {
        var result = AnprEventParser.Parse(AnprTestData.HeartbeatXml(), "application/xml");

        result.Kind.Should().Be(AnprParseKind.Heartbeat);
        result.Plate.Should().BeNull();
    }

    [Theory]
    [InlineData("VMD")]
    [InlineData("linedetection")]
    [InlineData("fielddetection")]
    [InlineData("IO")]
    public void OtherAlarms_AreIgnored(string eventType)
    {
        var xml = AnprTestData.AnprXml("ABC1234", eventType: eventType);

        AnprEventParser.Parse(xml).Kind.Should().Be(AnprParseKind.Ignored);
    }

    [Fact]
    public void InactiveAnprEvent_IsIgnored()
    {
        AnprEventParser.Parse(AnprTestData.AnprXml("ABC1234", eventState: "inactive")).Kind.Should().Be(AnprParseKind.Ignored);
    }

    [Fact]
    public void AnprEventWithoutPlate_IsNoPlate()
    {
        AnprEventParser.Parse(AnprTestData.AnprXml(null)).Kind.Should().Be(AnprParseKind.NoPlate);
        AnprEventParser.Parse(AnprTestData.AnprXml("   ")).Kind.Should().Be(AnprParseKind.NoPlate);
        AnprEventParser.Parse(AnprTestData.AnprXml("X", includeAnprElement: false)).Kind.Should().Be(AnprParseKind.NoPlate);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("UNKNOWN")]
    [InlineData("none")]
    [InlineData("null")]
    [InlineData("N/A")]
    [InlineData("<b>x</b>")]
    public void PlaceholderPlates_AreInvalid(string plate)
    {
        var xmlSafe = global::System.Security.SecurityElement.Escape(plate);

        var result = AnprEventParser.Parse(AnprTestData.AnprXml(xmlSafe));

        result.Kind.Should().Be(AnprParseKind.InvalidPlate);
        result.Plate.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<not-closed>")]
    [InlineData("<EventNotificationAlert><eventType>ANPR</EventNotificationAlert>")]
    [InlineData("{ \"eventType\": ")]
    [InlineData("\u0001\u0002 binary \u0003")]
    public void BrokenPayloads_NeverThrow_AndAreNotPlates(string payload)
    {
        var result = AnprEventParser.Parse(Encoding.UTF8.GetBytes(payload));

        result.Kind.Should().NotBe(AnprParseKind.Plate);
    }

    [Fact]
    public void ExternalEntities_AreNeverResolved()
    {
        var xml = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]>" +
            "<EventNotificationAlert><eventType>ANPR</eventType><ANPR><licensePlate>&xxe;</licensePlate></ANPR></EventNotificationAlert>");

        var result = AnprEventParser.Parse(xml);

        result.Kind.Should().Be(AnprParseKind.Malformed, "DTDs are prohibited outright");
        result.Plate.Should().BeNull();
    }

    [Fact]
    public void EntityExpansionBombs_AreRejectedQuickly()
    {
        var xml = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?><!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;\">" +
            "<!ENTITY lol3 \"&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;\">]>" +
            "<EventNotificationAlert><eventType>ANPR</eventType><ANPR><licensePlate>&lol3;</licensePlate></ANPR></EventNotificationAlert>");

        var timer = Stopwatch.StartNew();
        var result = AnprEventParser.Parse(xml);
        timer.Stop();

        result.Kind.Should().Be(AnprParseKind.Malformed);
        timer.ElapsedMilliseconds.Should().BeLessThan(1000);
    }

    [Fact]
    public void DeeplyNestedJson_IsRejected()
    {
        var json = Encoding.UTF8.GetBytes(new string('[', 200) + new string(']', 200));

        AnprEventParser.Parse(json, "application/json").Kind.Should().NotBe(AnprParseKind.Plate);
    }

    [Fact]
    public void Utf8Bom_AndLeadingWhitespace_AreTolerated()
    {
        var withBom = AnprTestData.Concat(new byte[] { 0xEF, 0xBB, 0xBF }, AnprTestData.AnprXml("BOM-1234"));

        AnprEventParser.Parse(withBom).Plate.Should().Be("BOM-1234");
        AnprEventParser.Parse(AnprTestData.Concat(Encoding.UTF8.GetBytes("\r\n  "), AnprTestData.AnprXml("WS-1234"))).Plate.Should().Be("WS-1234");
    }

    [Fact]
    public void MissingOrJunkConfidence_IsNull()
    {
        AnprEventParser.Parse(AnprTestData.AnprXml("ABC1234", confidence: null)).Confidence.Should().BeNull();

        var junk = Encoding.UTF8.GetBytes(
            "<EventNotificationAlert><eventType>ANPR</eventType><ANPR><licensePlate>ABC1234</licensePlate><confidenceLevel>high</confidenceLevel></ANPR></EventNotificationAlert>");
        AnprEventParser.Parse(junk).Confidence.Should().BeNull();
    }

    [Fact]
    public void WhitespaceAroundThePlate_IsTrimmed_AndCaseNormalised()
    {
        var xml = Encoding.UTF8.GetBytes(
            "<EventNotificationAlert><eventType>ANPR</eventType><ANPR><licensePlate>\r\n   wp-1234 \t</licensePlate></ANPR></EventNotificationAlert>");

        AnprEventParser.Parse(xml).Plate.Should().Be("WP-1234");
    }

    [Fact]
    public void RootThatIsNotAnAlert_IsIgnored()
    {
        var xml = Encoding.UTF8.GetBytes("<ResponseStatus><statusCode>1</statusCode></ResponseStatus>");

        AnprEventParser.Parse(xml).Kind.Should().Be(AnprParseKind.Ignored);
    }
}
