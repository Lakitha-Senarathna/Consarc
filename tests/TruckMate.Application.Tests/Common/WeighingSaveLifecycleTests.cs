using FluentAssertions;
using TruckMate.Application.Common;

namespace TruckMate.Application.Tests.Common;

public sealed class WeighingSaveLifecycleTests
{
    [Fact]
    public void CloseAttemptDuringFirstWeightSave_IsBlocked()
    {
        var lifecycle = new WeighingSaveLifecycle();

        lifecycle.TryBegin().Should().BeTrue();

        lifecycle.IsCloseBlocked.Should().BeTrue();
    }

    [Fact]
    public void CloseAttemptDuringSecondWeightSave_IsBlocked_AndASecondSaveCannotStart()
    {
        var lifecycle = new WeighingSaveLifecycle();
        lifecycle.TryBegin();

        lifecycle.IsCloseBlocked.Should().BeTrue();
        lifecycle.TryBegin().Should().BeFalse("a save that is already running must not be started again");
    }

    [Fact]
    public void SuccessfulSave_AllowsCloseAndDoesNotReEnableSave()
    {
        var lifecycle = new WeighingSaveLifecycle();
        lifecycle.TryBegin();

        lifecycle.MarkCompleted();
        lifecycle.EndAttempt();

        lifecycle.IsCompleted.Should().BeTrue();
        lifecycle.IsCloseBlocked.Should().BeFalse();
        lifecycle.CanStartSave.Should().BeFalse("Save Final must not re-enable after a successful save");
        lifecycle.TryBegin().Should().BeFalse();
    }

    [Fact]
    public void FailedSave_AllowsCloseAndAllowsRetry()
    {
        var lifecycle = new WeighingSaveLifecycle();
        lifecycle.TryBegin();

        lifecycle.EndAttempt();

        lifecycle.IsCompleted.Should().BeFalse();
        lifecycle.IsCloseBlocked.Should().BeFalse();
        lifecycle.CanStartSave.Should().BeTrue();
        lifecycle.TryBegin().Should().BeTrue();
    }

    [Fact]
    public void IdleWindow_CanBeClosed()
    {
        new WeighingSaveLifecycle().IsCloseBlocked.Should().BeFalse();
    }
}
