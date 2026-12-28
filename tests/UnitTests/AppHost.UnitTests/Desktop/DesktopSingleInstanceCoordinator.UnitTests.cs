using System.Text;
using System.Threading.Channels;
using Reaparr.Environment;

namespace Reaparr.AppHost.UnitTests;

public class DesktopSingleInstanceCoordinatorUnitTests : BaseUnitTest<DesktopSingleInstanceCoordinator>
{
    private static int _instanceNameCounter;

    [Test]
    public void ShouldReturnSuccess_WhenStartListenerRunsMoreThanOnce()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var firstResult = sut.StartListener(_ => Task.FromResult(Result.Ok()), CancellationToken);
        var secondResult = sut.StartListener(_ => Task.FromResult(Result.Ok()), CancellationToken);

        // Assert
        firstResult.IsSuccess.ShouldBeTrue();
        secondResult.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ShouldAcquirePrimaryOwnershipOnlyOnce_WhenMutexIsAlreadyOwnedByThisCoordinator()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var firstAcquire = sut.TryAcquirePrimaryOwnership();
        var secondAcquire = sut.TryAcquirePrimaryOwnership();

        // Assert
        firstAcquire.ShouldBeTrue();
        secondAcquire.ShouldBeTrue();
    }

    [Test]
    public void ShouldReturnFalse_WhenAnotherCoordinatorOwnsPrimaryMutex()
    {
        // Arrange
        var instanceName = CreateInstanceName();
        using var primary = CreateSut(instanceName);
        using var secondary = CreateSut(instanceName);
        primary.TryAcquirePrimaryOwnership().ShouldBeTrue();

        // Act
        var secondaryAcquire = secondary.TryAcquirePrimaryOwnership();

        // Assert
        secondaryAcquire.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReleasePrimaryOwnership_WhenDisposedOnAnotherThreadWhileSecondaryIsRejected()
    {
        // Arrange
        var instanceName = CreateInstanceName();
        var primary = CreateSut(instanceName);
        using var secondary = CreateSut(instanceName);
        using var reacquired = CreateSut(instanceName);

        // Act
        primary.TryAcquirePrimaryOwnership().ShouldBeTrue();
        secondary.TryAcquirePrimaryOwnership().ShouldBeFalse();
        await Task.Factory.StartNew(
            primary.Dispose,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );

        // Assert
        reacquired.TryAcquirePrimaryOwnership().ShouldBeTrue();
        secondary.TryAcquirePrimaryOwnership().ShouldBeFalse();
    }

    [Test]
    [Arguments("/tmp/Reaparr-dev.AppImage", "/opt/reaparr/dev")]
    [Arguments(null, "/opt/reaparr/dev")]
    public void ShouldUseSameDerivedInstanceName_WhenExecutionIdentityMatches(
        string? appImagePath,
        string appBaseDirectory
    )
    {
        // Arrange
        var instanceName = CreateInstanceName();
        using var primary = CreateSut(instanceName, appImagePath: appImagePath, appBaseDirectory: appBaseDirectory);
        using var secondary = CreateSut(instanceName, appImagePath: appImagePath, appBaseDirectory: appBaseDirectory);
        primary.TryAcquirePrimaryOwnership().ShouldBeTrue();

        // Act
        var secondaryAcquire = secondary.TryAcquirePrimaryOwnership();

        // Assert
        secondaryAcquire.ShouldBeFalse();
    }

    [Test]
    public void ShouldUseDifferentDerivedInstanceNames_WhenExecutionIdentityDiffers()
    {
        // Arrange
        var instanceName = CreateInstanceName();
        using var primary = CreateSut(
            instanceName,
            appImagePath: "/tmp/Reaparr-dev.AppImage",
            appBaseDirectory: "/opt/reaparr/dev"
        );
        using var secondary = CreateSut(
            instanceName,
            appImagePath: "/tmp/Reaparr-release.AppImage",
            appBaseDirectory: "/opt/reaparr/release"
        );
        primary.TryAcquirePrimaryOwnership().ShouldBeTrue();

        // Act
        var secondaryAcquire = secondary.TryAcquirePrimaryOwnership();

        // Assert
        secondaryAcquire.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldSignalListener_WhenPrimaryListenerReceivesSignal()
    {
        // Arrange
        using var sut = CreateSut();
        var signalReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var listenerResult = sut.StartListener(
            _ =>
            {
                signalReceived.SetResult();
                return Task.FromResult(Result.Ok());
            },
            CancellationToken
        );

        // Act
        var signalResult = await sut.SignalPrimaryInstanceAsync(CancellationToken);
        var signalTask = await Task.WhenAny(
            signalReceived.Task,
            Task.Delay(TimeSpan.FromSeconds(2), CancellationToken)
        );

        // Assert
        signalTask.ShouldBe(signalReceived.Task);
        listenerResult.IsSuccess.ShouldBeTrue();
        signalResult.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ShouldReturnFailureImmediately_WhenListenerEndpointIsAlreadyBound()
    {
        // Arrange
        var instanceName = CreateInstanceName();
        using var primary = CreateSut(instanceName);
        using var duplicate = CreateSut(instanceName);
        primary.StartListener(_ => Task.FromResult(Result.Ok()), CancellationToken).IsSuccess.ShouldBeTrue();

        // Act
        var result = duplicate.StartListener(_ => Task.FromResult(Result.Ok()), CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>();
    }

    [Test]
    [Arguments('a')]
    [Arguments('界')]
    public async Task ShouldRouteRepeatedSignalsToMatchingInstallation_WhenInstanceNameIsLong(char character)
    {
        // Arrange
        var instanceName = CreateInstanceName() + new string(character, 96);
        using var primary = CreateSut(instanceName, appBaseDirectory: "/opt/reaparr/dev");
        using var secondary = CreateSut(instanceName, appBaseDirectory: "/opt/reaparr/dev");
        using var other = CreateSut(instanceName, appBaseDirectory: "/opt/reaparr/release");
        var received = Channel.CreateUnbounded<bool>();
        var otherSignals = 0;
        other
            .StartListener(
                _ =>
                {
                    Interlocked.Increment(ref otherSignals);
                    return Task.FromResult(Result.Ok());
                },
                CancellationToken
            )
            .IsSuccess.ShouldBeTrue();
        primary
            .StartListener(
                _ =>
                {
                    received.Writer.TryWrite(true);
                    return Task.FromResult(Result.Ok());
                },
                CancellationToken
            )
            .IsSuccess.ShouldBeTrue();

        // Act
        for (var i = 0; i < 2; i++)
        {
            var result = await secondary.SignalPrimaryInstanceAsync(CancellationToken);
            result.IsSuccess.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
            (
                await received
                    .Reader.ReadAsync(CancellationToken)
                    .AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(5), CancellationToken)
            ).ShouldBeTrue();
        }

        // Assert
        otherSignals.ShouldBe(0);
        received.Reader.TryRead(out _).ShouldBeFalse();
    }

    [Test]
    public async Task ShouldReturnFailure_WhenNoPrimaryListenerReceivesSignal()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var result = await sut.SignalPrimaryInstanceAsync(CancellationToken);

        // Assert
        result.IsFailed.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldAcceptCompleteRelaunchSignal_WhenStreamReturnsOneBytePerRead()
    {
        // Arrange
        using var stream = new FragmentedSignalStream("show");

        // Act
        var isRelaunch = await DesktopSingleInstanceCoordinator.IsRelaunchSignalAsync(stream, CancellationToken);

        // Assert
        isRelaunch.ShouldBeTrue();
    }

    [Test]
    [Arguments("")]
    [Arguments("sho")]
    [Arguments("shox")]
    public async Task ShouldRejectRelaunchSignal_WhenMessageIsEmptyTruncatedOrInvalid(string message)
    {
        // Arrange
        using var stream = new FragmentedSignalStream(message);

        // Act
        var isRelaunch = await DesktopSingleInstanceCoordinator.IsRelaunchSignalAsync(stream, CancellationToken);

        // Assert
        isRelaunch.ShouldBeFalse();
    }

    [Test]
    public async Task ShouldHonorCancellation_WhenRelaunchSignalReadIsPending()
    {
        // Arrange
        using var stream = new WaitingSignalStream();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        var deadline = TimeSpan.FromSeconds(10);

        // Act
        var read = DesktopSingleInstanceCoordinator.IsRelaunchSignalAsync(stream, cancelled.Token).AsTask();
        await stream.ReadStarted.Task.WaitAsync(deadline, CancellationToken);
        read.IsCompleted.ShouldBeFalse();
        await cancelled.CancelAsync();
        var exception = await Should.ThrowAsync<OperationCanceledException>(async () =>
            await read.WaitAsync(deadline, CancellationToken)
        );

        // Assert
        exception.CancellationToken.ShouldBe(cancelled.Token);
    }

    private sealed class FragmentedSignalStream(string message) : MemoryStream(Encoding.UTF8.GetBytes(message))
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
    }

    private sealed class WaitingSignalStream : MemoryStream
    {
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            ReadStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    private DesktopSingleInstanceCoordinator CreateSut(
        string? instanceName = null,
        string? appImagePath = null,
        string? appBaseDirectory = null
    ) =>
        new(
            Log,
            new AppRuntimeInfo(),
            instanceName ?? CreateInstanceName(),
            appImagePath is null ? null : () => appImagePath,
            appBaseDirectory is null ? null : () => appBaseDirectory
        );

    private static string CreateInstanceName() =>
        $"Reaparr.Desktop.SingleInstance.Tests.{System.Environment.ProcessId}.{Interlocked.Increment(ref _instanceNameCounter)}";
}
