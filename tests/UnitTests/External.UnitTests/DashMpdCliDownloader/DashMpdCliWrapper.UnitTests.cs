using System.Reflection;
using Reaparr.External.Contracts;

namespace Reaparr.External.UnitTests;

public class DashMpdCliWrapperUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldEmitSuccessfulCompletion_WhenProcessExitsZero()
    {
        var wrapper = CreateWrapper("/usr/bin/true");
        var completedTcs = new TaskCompletionSource<DashDownloadCompletedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var completedObservableTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var subscription = wrapper.DownloadCompleted.Subscribe(
            args => completedTcs.TrySetResult(args),
            () => completedObservableTcs.TrySetResult(true)
        );

        var result = await wrapper.StartAsync(CreateOptions());
        var completed = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var observableCompleted = await completedObservableTcs.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            CancellationToken
        );

        result.IsSuccess.ShouldBeTrue();
        completed.IsSuccess.ShouldBeTrue();
        completed.Cancelled.ShouldBeFalse();
        completed.ExitCode.ShouldBe(0);
        completed.Result.IsSuccess.ShouldBeTrue();
        observableCompleted.ShouldBeTrue();

        await wrapper.DisposeAsync();
    }

    [Test]
    public async Task ShouldEmitFailedCompletion_WhenProcessExitsNonZero()
    {
        var wrapper = CreateWrapper("/usr/bin/false");
        var completedTcs = new TaskCompletionSource<DashDownloadCompletedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var completedObservableTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var subscription = wrapper.DownloadCompleted.Subscribe(
            args => completedTcs.TrySetResult(args),
            () => completedObservableTcs.TrySetResult(true)
        );

        var result = await wrapper.StartAsync(CreateOptions());
        var completed = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        var observableCompleted = await completedObservableTcs.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            CancellationToken
        );

        result.IsFailed.ShouldBeTrue();
        completed.IsSuccess.ShouldBeFalse();
        completed.Cancelled.ShouldBeFalse();
        completed.ExitCode.ShouldNotBeNull();
        completed.Result.IsFailed.ShouldBeTrue();
        observableCompleted.ShouldBeTrue();

        await wrapper.DisposeAsync();
    }

    [Test]
    [Arguments("requesting DASH manifest: reqwest::Error { kind: Status(400, None) }", 400)]
    [Arguments("requesting DASH manifest: reqwest::Error { kind: Status(404, None) }", 404)]
    [Arguments("fetching segment: reqwest::Error { kind: Status(404, None) }", 404)]
    [Arguments("requesting DASH manifest: reqwest::Error { kind: Status(503, None) }", 504)]
    [Arguments("requesting DASH manifest: connection timed out", 504)]
    public async Task ShouldDistinguishRejectedManifestsFromTransientFailures(string diagnostic, int expectedStatus)
    {
        // Arrange
        await using var wrapper = CreateWrapper("/usr/bin/false");
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var handleLine = typeof(DashMpdCliWrapper).GetMethod("HandleStdoutLine", flags).ShouldNotBeNull();
        var failure = typeof(DashMpdCliWrapper).GetMethod("CreateFailureResult", flags).ShouldNotBeNull();
        var line = $$"""{"level":"ERROR","message":"Download failed: network error {{diagnostic}}"}""";

        // Act
        handleLine.Invoke(wrapper, [line]);
        var result = failure.Invoke(wrapper, [1]).ShouldBeOfType<Result>();

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain(diagnostic);
        result.GetStatusCode().ShouldBe(expectedStatus);
        result.Has404NotFoundError().ShouldBe(expectedStatus == 404);
        result.IsServerUnreachable().ShouldBe(expectedStatus == 504);
    }

    [Test]
    public async Task ShouldFailStart_WhenBinaryIsMissing()
    {
        // Arrange
        await using var wrapper = CreateWrapper(
            Path.Combine(Path.GetTempPath(), $"reaparr-missing-dash-{Guid.NewGuid():N}")
        );

        // Act
        var result = await wrapper.StartAsync(CreateOptions());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("binary not found");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task ShouldFailStart_WhenMpdUrlIsMissing(string mpdUrl)
    {
        // Arrange
        await using var wrapper = CreateWrapper("/usr/bin/true");
        var options = CreateOptions() with { MpdUrl = mpdUrl };

        // Act
        var result = await wrapper.StartAsync(options);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("MPD URL");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task ShouldFailStart_WhenOutputIsMissing(string output)
    {
        // Arrange
        await using var wrapper = CreateWrapper("/usr/bin/true");
        var options = CreateOptions() with { Output = output };

        // Act
        var result = await wrapper.StartAsync(options);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("Output path");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task ShouldFailStart_WhenWorkingDirectoryIsMissing(string workingDirectory)
    {
        // Arrange
        await using var wrapper = CreateWrapper("/usr/bin/true");
        var options = CreateOptions() with { WorkingDirectory = workingDirectory };

        // Act
        var result = await wrapper.StartAsync(options);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Single().Message.ShouldContain("Working directory");
    }

    [Test]
    public async Task ShouldAwaitNativeRunnerBeforeStopCompletes()
    {
        // Arrange
        var wrapper = CreateWrapper("/usr/bin/yes");
        var outputEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shouldBlockOutput = 1;
        using var subscription = wrapper.StandardOutput.Subscribe(_ =>
        {
            if (Interlocked.Exchange(ref shouldBlockOutput, 0) == 1)
            {
                outputEntered.TrySetResult();
                outputRelease.Task.GetAwaiter().GetResult();
            }
        });

        try
        {
            var startTask = Task.Run(() => wrapper.StartAsync(CreateOptions("--")), CancellationToken);
            await outputEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            // Act
            var stopTask = Task.Run(() => wrapper.StopAsync(), CancellationToken);

            // Assert
            stopTask.IsCompleted.ShouldBeFalse();
            outputRelease.TrySetResult();
            var stopResult = await stopTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var startResult = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            stopResult.IsCancelled.ShouldBeTrue();
            startResult.IsCancelled.ShouldBeTrue();
        }
        finally
        {
            outputRelease.TrySetResult();
            await wrapper.DisposeAsync();
        }
    }

    [Test]
    public async Task ShouldAwaitNativeRunnerBeforeDisposeCompletesAndSubjectsClose()
    {
        // Arrange
        var wrapper = CreateWrapper("/usr/bin/yes");
        var outputEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subjectsCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shouldBlockOutput = 1;
        using var subscription = wrapper.StandardOutput.Subscribe(
            _ =>
            {
                if (Interlocked.Exchange(ref shouldBlockOutput, 0) == 1)
                {
                    outputEntered.TrySetResult();
                    outputRelease.Task.GetAwaiter().GetResult();
                }
            },
            () => subjectsCompleted.TrySetResult()
        );

        try
        {
            var startTask = Task.Run(() => wrapper.StartAsync(CreateOptions("--")), CancellationToken);
            await outputEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

            // Act
            var disposeTask = Task.Run(() => wrapper.DisposeAsync().AsTask(), CancellationToken);

            // Assert
            disposeTask.IsCompleted.ShouldBeFalse();
            subjectsCompleted.Task.IsCompleted.ShouldBeFalse();
            outputRelease.TrySetResult();
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var startResult = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            startResult.IsCancelled.ShouldBeTrue();
            await subjectsCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        }
        finally
        {
            outputRelease.TrySetResult();
            await wrapper.DisposeAsync();
        }
    }

    private static DashMpdCliWrapper CreateWrapper(string binaryPath)
    {
        var fileSystem = new System.IO.Abstractions.FileSystem();
        var logger = new LoggerConfiguration().CreateLogger();
        var wrapper = new DashMpdCliWrapper(logger, fileSystem.File);

        var binaryPathField = typeof(DashMpdCliWrapper).GetField(
            "_binaryPath",
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        binaryPathField.ShouldNotBeNull();
        binaryPathField.SetValue(wrapper, binaryPath);

        return wrapper;
    }

    private static DashMpdCliOptions CreateOptions(string mpdUrl = "https://example.com/manifest.mpd")
    {
        var workingDirectory = Path.Combine(Path.GetTempPath(), $"reaparr-dash-wrapper-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workingDirectory);

        return new DashMpdCliOptions
        {
            MpdUrl = mpdUrl,
            Output = Path.Combine(workingDirectory, "output.mkv.reaptemp"),
            WorkingDirectory = workingDirectory,
            Quiet = true,
        };
    }
}
