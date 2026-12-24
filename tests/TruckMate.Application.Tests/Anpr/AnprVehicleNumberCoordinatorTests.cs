using FluentAssertions;
using TruckMate.Application.Anpr;

namespace TruckMate.Application.Tests.Anpr;

/// <summary>
/// The First Weight vehicle number rules (scenarios A to E of the ANPR specification), tested without any UI.
/// A tiny fake "form" mimics what the Operation screen does: it forwards typing to OnOperatorEdit and applies fills.
/// </summary>
public sealed class AnprVehicleNumberCoordinatorTests
{
    private sealed class FakeForm
    {
        public AnprVehicleNumberCoordinator Coordinator { get; } = new();
        public string VehicleNumber { get; private set; } = string.Empty;

        /// <summary>The operator types or pastes (also used for "Use Detected Number" and clearing the box).</summary>
        public void OperatorSets(string text)
        {
            VehicleNumber = text;
            Coordinator.OnOperatorEdit(text);
        }

        public AnprFieldDecision Detect(string plate)
        {
            var decision = Coordinator.OnPlateDetected(plate, VehicleNumber);
            if (decision.Action == AnprFieldAction.FillField)
                VehicleNumber = decision.Plate; // programmatic: does NOT count as an operator edit
            return decision;
        }

        /// <summary>A new form starts (the screen empties the field after a weighing).</summary>
        public void NewForm()
        {
            VehicleNumber = string.Empty;
            Coordinator.StartNewForm();
        }
    }

    [Fact]
    public void ScenarioA_EmptyUntouchedField_ReceivesTheDetectedPlate()
    {
        var form = new FakeForm();

        var decision = form.Detect("WP-1234");

        decision.Action.Should().Be(AnprFieldAction.FillField);
        form.VehicleNumber.Should().Be("WP-1234");
        form.Coordinator.IsVehicleNumberManuallyEdited.Should().BeFalse("ANPR fills are not operator edits");
        form.Coordinator.Suggestion.Should().BeNull();
    }

    [Fact]
    public void ScenarioB_OperatorCorrection_IsNeverOverwrittenByLaterEvents()
    {
        var form = new FakeForm();
        form.Detect("WP-1238");               // camera misreads
        form.OperatorSets("WP-1234");         // operator corrects it

        var again = form.Detect("WP-1238");   // camera keeps reporting the wrong plate
        var other = form.Detect("CP-9999");

        form.VehicleNumber.Should().Be("WP-1234");
        form.Coordinator.IsVehicleNumberManuallyEdited.Should().BeTrue();
        again.Action.Should().Be(AnprFieldAction.ShowSuggestion);
        other.Action.Should().Be(AnprFieldAction.ShowSuggestion);
    }

    [Fact]
    public void ScenarioC_ExistingManualInput_IsKept_AndNewPlateBecomesASuggestion()
    {
        var form = new FakeForm();
        form.OperatorSets("AB-0001");

        var decision = form.Detect("WP-1234");

        decision.Action.Should().Be(AnprFieldAction.ShowSuggestion);
        decision.Plate.Should().Be("WP-1234");
        form.VehicleNumber.Should().Be("AB-0001");
        form.Coordinator.Suggestion.Should().Be("WP-1234");
    }

    [Fact]
    public void ScenarioC_SameSuggestionAgain_DoesNotChurnTheUi()
    {
        var form = new FakeForm();
        form.OperatorSets("AB-0001");
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.ShowSuggestion);

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
    }

    [Fact]
    public void ScenarioC_OperatorAlreadyTypedTheDetectedPlate_NoSuggestionIsShown()
    {
        var form = new FakeForm();
        form.OperatorSets("wp-1234");

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
        form.Coordinator.Suggestion.Should().BeNull();
    }

    [Fact]
    public void UseDetectedNumber_CountsAsManualEdit_AndClearsTheSuggestion()
    {
        var form = new FakeForm();
        form.OperatorSets("AB-0001");
        form.Detect("WP-1234");

        form.OperatorSets(form.Coordinator.Suggestion!); // button click goes through the normal setter

        form.VehicleNumber.Should().Be("WP-1234");
        form.Coordinator.Suggestion.Should().BeNull();
        form.Coordinator.IsVehicleNumberManuallyEdited.Should().BeTrue();
    }

    [Fact]
    public void ScenarioD_NewForm_ResetsTheManualOverride_SoAnprCanFillAgain()
    {
        var form = new FakeForm();
        form.OperatorSets("WP-1234");
        form.Detect("CP-1111");
        form.Coordinator.IsVehicleNumberManuallyEdited.Should().BeTrue();

        form.NewForm();

        form.Coordinator.IsVehicleNumberManuallyEdited.Should().BeFalse();
        form.Coordinator.Suggestion.Should().BeNull();
        form.Detect("NB-4321").Action.Should().Be(AnprFieldAction.FillField);
        form.VehicleNumber.Should().Be("NB-4321");
    }

    [Fact]
    public void ScenarioE_LateEvent_WhileWeighingIsLocked_ChangesNothing()
    {
        var form = new FakeForm();
        form.OperatorSets("WP-1234");
        form.Coordinator.Lock();              // PROCEED pressed: weighing window open / saving / saved

        var decision = form.Detect("ZZ-0000");

        decision.Action.Should().Be(AnprFieldAction.Ignore);
        form.VehicleNumber.Should().Be("WP-1234");
        form.Coordinator.Suggestion.Should().BeNull();
    }

    [Fact]
    public void ScenarioE_LockedEmptyField_IsNotFilled_EitherAndLocksNest()
    {
        var form = new FakeForm();
        form.Coordinator.Lock();
        form.Coordinator.Lock();

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
        form.VehicleNumber.Should().BeEmpty();

        form.Coordinator.Unlock();
        form.Coordinator.IsLocked.Should().BeTrue("one lock is still held");
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);

        form.Coordinator.Unlock();
        form.Coordinator.IsLocked.Should().BeFalse();
        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.FillField);
    }

    [Fact]
    public void LockingWithdrawsAnyShowingSuggestion()
    {
        var form = new FakeForm();
        form.OperatorSets("AB-0001");
        form.Detect("WP-1234");

        form.Coordinator.Lock();

        form.Coordinator.Suggestion.Should().BeNull();
    }

    [Fact]
    public void UnlockWithoutLock_DoesNotGoNegative()
    {
        var coordinator = new AnprVehicleNumberCoordinator();

        coordinator.Unlock();
        coordinator.Lock();

        coordinator.IsLocked.Should().BeTrue();
    }

    [Fact]
    public void UntouchedAnprValue_IsReplacedByANewerPlate_UntilTheOperatorTouchesIt()
    {
        var form = new FakeForm();
        form.Detect("AA-1111").Action.Should().Be(AnprFieldAction.FillField);

        form.Detect("BB-2222").Action.Should().Be(AnprFieldAction.FillField);
        form.VehicleNumber.Should().Be("BB-2222");

        form.OperatorSets("BB-2222X");
        form.Detect("CC-3333").Action.Should().Be(AnprFieldAction.ShowSuggestion);
        form.VehicleNumber.Should().Be("BB-2222X");
    }

    [Fact]
    public void SamePlateAlreadyInTheField_IsIgnored()
    {
        var form = new FakeForm();
        form.Detect("WP-1234");

        form.Detect("WP-1234").Action.Should().Be(AnprFieldAction.Ignore);
    }

    [Fact]
    public void OperatorClearingTheField_KeepsTheOverride_SoTheCameraOnlySuggests()
    {
        var form = new FakeForm();
        form.Detect("WP-1234");
        form.OperatorSets(string.Empty);

        var decision = form.Detect("CP-5555");

        decision.Action.Should().Be(AnprFieldAction.ShowSuggestion);
        form.VehicleNumber.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankPlates_AreIgnored(string plate)
    {
        new AnprVehicleNumberCoordinator().OnPlateDetected(plate, string.Empty).Action.Should().Be(AnprFieldAction.Ignore);
    }

    [Fact]
    public async Task ConcurrentCalls_KeepTheStateConsistent()
    {
        var coordinator = new AnprVehicleNumberCoordinator();

        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (var n = 0; n < 2000; n++)
            {
                coordinator.OnPlateDetected($"AA-{n % 10:D4}", "x");
                if (n % 50 == 0) coordinator.OnOperatorEdit("typed");
                if (n % 70 == 0) coordinator.StartNewForm();
                if (n % 90 == 0) { coordinator.Lock(); coordinator.Unlock(); }
            }
        }));

        await Task.WhenAll(tasks);

        coordinator.IsLocked.Should().BeFalse();
    }
}
