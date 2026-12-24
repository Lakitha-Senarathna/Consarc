using FluentAssertions;
using TruckMate.Application.Anpr;

namespace TruckMate.Application.Tests.Anpr;

/// <summary>
/// The vehicle that was just weighed is still in front of the camera when the next form opens. Its plate must not fill (or be
/// suggested for) the next First Weight, and the operator's own typing always stays in charge.
/// </summary>
public sealed class AnprStalePlateTests
{
    private sealed class Clock
    {
        public DateTime Now { get; set; } = new(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc);
        public void Advance(TimeSpan by) => Now += by;
    }

    private sealed class Form
    {
        private readonly Clock _clock;

        public Form(Clock clock, TimeSpan? stale = null, TimeSpan? maxAge = null)
        {
            _clock = clock;
            Coordinator = new AnprVehicleNumberCoordinator(() => clock.Now, stale, maxAge);
        }

        public AnprVehicleNumberCoordinator Coordinator { get; }
        public string VehicleNumber { get; private set; } = string.Empty;

        public AnprFieldDecision Detect(string plate, DateTime? detectedAt = null)
        {
            var decision = Coordinator.OnPlateDetected(plate, VehicleNumber, detectedAt ?? _clock.Now);
            if (decision.Action == AnprFieldAction.FillField)
                VehicleNumber = decision.Plate;
            return decision;
        }

        public void OperatorSets(string text)
        {
            VehicleNumber = text;
            Coordinator.OnOperatorEdit(text);
        }

        public void FinishWeighing(string? handled)
        {
            VehicleNumber = string.Empty;
            Coordinator.StartNewForm(handled);
        }
    }

    [Fact]
    public void ThePlateJustWeighed_DoesNotFillTheNextForm()
    {
        var clock = new Clock();
        var form = new Form(clock);
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.FillField);

        form.FinishWeighing("WP-1234");

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore, "the truck is still on or near the scale");
        form.VehicleNumber.Should().BeEmpty();
        form.Coordinator.Suggestion.Should().BeNull("a stale plate is not even suggested");
    }

    [Fact]
    public void ARepeatedStalePlate_StaysSuppressed_AsLongAsTheCameraKeepsSeeingIt()
    {
        var clock = new Clock();
        var form = new Form(clock, stale: TimeSpan.FromMinutes(2));
        form.FinishWeighing("WP-1234");

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(90)); // each sighting is within the window of the previous one
            form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
        }

        form.VehicleNumber.Should().BeEmpty();
    }

    [Fact]
    public void ADifferentVehicle_IsFilledAtOnce_AndEndsTheSuppression()
    {
        var clock = new Clock();
        var form = new Form(clock);
        form.FinishWeighing("WP-1234");

        form.Detect("CP-5555").Action.Should().Be(AnprFieldAction.FillField);
        form.VehicleNumber.Should().Be("CP-5555");
        form.Coordinator.StalePlate.Should().BeNull();

        // The first vehicle comes back later (a new, different visit): it is no longer treated as stale.
        form.FinishWeighing(null);
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.FillField);
    }

    [Fact]
    public void AfterTheWindowWithoutASighting_TheSamePlateIsAcceptedAgain()
    {
        var clock = new Clock();
        var form = new Form(clock, stale: TimeSpan.FromMinutes(2));
        form.FinishWeighing("WP-1234");

        clock.Advance(TimeSpan.FromMinutes(3));

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.FillField);
    }

    [Fact]
    public void WhenNothingWasWeighed_NothingBecomesStale()
    {
        var clock = new Clock();
        var form = new Form(clock);
        form.Detect("WP-1234");

        form.FinishWeighing(null); // the weighing window was cancelled: the vehicle is still waiting

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.FillField);
    }

    [Fact]
    public void ManualEntry_AlwaysWins_OverStaleSuppression()
    {
        var clock = new Clock();
        var form = new Form(clock);
        form.FinishWeighing("WP-1234");

        form.OperatorSets("WP-1234"); // the operator deliberately weighs the same truck again

        form.VehicleNumber.Should().Be("WP-1234");
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore, "already what the operator typed");
        form.Detect("CP-9999").Action.Should().Be(AnprFieldAction.ShowSuggestion, "manual input keeps priority over a different plate");
        form.VehicleNumber.Should().Be("WP-1234");
    }

    [Fact]
    public void SuppressionIsComparedAfterNormalisation()
    {
        var clock = new Clock();
        var form = new Form(clock);

        form.FinishWeighing("  wp-1234 ");

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
    }

    [Fact]
    public void ADetectionThatIsTooOld_WhenItReachesTheScreen_IsDropped()
    {
        var clock = new Clock();
        var form = new Form(clock, maxAge: TimeSpan.FromSeconds(15));

        var detectedAt = clock.Now;
        clock.Advance(TimeSpan.FromSeconds(40)); // the UI thread was busy for a long time

        form.Detect("WP-1234", detectedAt).Action.Should().Be(AnprFieldAction.Ignore);
        form.VehicleNumber.Should().BeEmpty();

        form.Detect("WP-1234", clock.Now).Action.Should().Be(AnprFieldAction.FillField, "a fresh detection is fine");
    }

    [Fact]
    public void LockStillWinsOverEverything()
    {
        var clock = new Clock();
        var form = new Form(clock);
        form.Coordinator.Lock();

        form.Detect("CP-5555").Action.Should().Be(AnprFieldAction.Ignore);
    }

    [Fact]
    public void DefaultsAreSensible()
    {
        var coordinator = new AnprVehicleNumberCoordinator();

        coordinator.StalePlateWindow.Should().Be(TimeSpan.FromMinutes(2));
        coordinator.MaxDetectionAge.Should().Be(TimeSpan.FromSeconds(15));
    }
}
