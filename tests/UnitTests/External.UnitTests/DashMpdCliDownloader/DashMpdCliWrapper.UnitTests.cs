using System.Reflection;
using Reaparr.External.Contracts;

namespace Reaparr.External.UnitTests;

public class DashMpdCliWrapperUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldEmitSuccessfulCompletion_WhenProcessExitsZero()
    {
        await using var wrapper = CreateWrapper("/usr/bin/true");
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
        result.Errors.ShouldBeEmpty();
        completed.IsSuccess.ShouldBeTrue();
        completed.Cancelled.ShouldBeFalse();
        completed.ExitCode.ShouldBe(0);
        completed.Result.IsSuccess.ShouldBeTrue();
        completed.Result.Errors.ShouldBeEmpty();
        observableCompleted.ShouldBeTrue();
    }

    [Test]
    public async Task ShouldEmitFailedCompletion_WhenProcessExitsNonZero()
    {
        await using var wrapper = CreateWrapper("/usr/bin/false");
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
        completed.ExitCode.ShouldBe(1);
        completed.Result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        var error = result.Errors.Single();
        error.Message.ShouldContain("exited with code 1");
        completed.Result.Errors.Single().Message.ShouldBe(error.Message);
        observableCompleted.ShouldBeTrue();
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
            await Should.ThrowAsync<InvalidOperationException>(() => wrapper.StartAsync(CreateOptions("--")));
            var stopTask = wrapper.StopAsync();
            var concurrentStop = wrapper.StopAsync();

            // Assert
            stopTask.IsCompleted.ShouldBeFalse();
            concurrentStop.IsCompleted.ShouldBeFalse();
            outputRelease.TrySetResult();
            var stopResult = await stopTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var startResult = await startTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            stopResult.IsCancelled.ShouldBeTrue();
            startResult.IsCancelled.ShouldBeTrue();
            (await concurrentStop.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken)).IsCancelled.ShouldBeTrue();
            (await wrapper.StartAsync(CreateOptions())).IsCancelled.ShouldBeTrue();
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
            var disposeTask = wrapper.DisposeAsync().AsTask();
            var concurrentDispose = wrapper.DisposeAsync().AsTask();

            // Assert
            disposeTask.IsCompleted.ShouldBeFalse();
            concurrentDispose.IsCompleted.ShouldBeFalse();
            subjectsCompleted.Task.IsCompleted.ShouldBeFalse();
            outputRelease.TrySetResult();
            await disposeTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            await concurrentDispose.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
            var rejected = await wrapper.StartAsync(CreateOptions());
            rejected.IsFailed.ShouldBeTrue();
            rejected.Errors.Single().Message.ShouldContain("disposed");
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
        var workingDirectory = Path.GetTempPath();

        return new DashMpdCliOptions
        {
            MpdUrl = mpdUrl,
            Output = Path.Combine(workingDirectory, $"reaparr-dash-{Guid.NewGuid():N}.mkv.reaptemp"),
            WorkingDirectory = workingDirectory,
            Quiet = true,
        };
    }
}
