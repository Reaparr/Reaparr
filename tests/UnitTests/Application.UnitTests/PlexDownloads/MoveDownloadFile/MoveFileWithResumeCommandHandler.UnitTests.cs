namespace Reaparr.Application.UnitTests;

public class MoveFileWithResumeCommandHandlerUnitTests : BaseUnitTest<MoveFileWithResumeCommandHandler>
{
    private static byte[] CreateBytes(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++)
            data[i] = (byte)('A' + (i % 26));
        return data;
    }

    [Test]
    public async Task ExecuteAsync_CopiesSmallFile_SuccessAndContentMatches()
    {
        var sourcePath = "/test/source.bin";
        var targetPath = "/test/target.bin";
        var content = CreateBytes(256 * 1024);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        MoveFileTransferProgressDTO? lastProgress = null;
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = p => lastProgress = p,
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        await using var targetStream = file.Open(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var readBack = new byte[targetStream.Length];
        _ = await targetStream.ReadAsync(readBack, 0, readBack.Length, CancellationToken.None);

        readBack.ShouldBe(content);
        lastProgress.ShouldNotBeNull();
        lastProgress!.Transferred.ShouldBe(content.LongLength);
        lastProgress.DataTotal.ShouldBe(content.LongLength);
        lastProgress.FileTransferSpeed.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Test]
    public async Task ExecuteAsync_ReportsProgressMultipleTimes_ForLargeFile()
    {
        var sourcePath = "/test/source-large.bin";
        var targetPath = "/test/target-large.bin";
        var content = CreateBytes(2_500_000); // ~2.5 MB -> 3 iterations with 1MB buffer

        var progress = new List<MoveFileTransferProgressDTO>();

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = progress.Add,
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        progress.Select(p => p.Transferred).ShouldBe([1_048_576L, 2_097_152L, 2_500_000L]);
        progress.ShouldAllBe(p => p.DataTotal == content.Length && p.FileTransferSpeed >= 0);
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(sourcePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    public async Task ExecuteAsync_ResumeFromOffset_WritesRemainderOnly()
    {
        var sourcePath = "/test/source-resume.bin";
        var targetPath = "/test/target-resume.bin";
        var content = CreateBytes(1_500_000); // 1.5 MB
        var offset = 1_000_000; // 1 MB

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));

            // Pre-populate target with first offset bytes
            fs.AddFile(targetPath, new MockFileData(content.Take(offset).ToArray()));
        });

        MoveFileTransferProgressDTO? last = null;
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.LongLength,
            Progress = p => last = p,
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        await using var targetStream = file.Open(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var readBack = new byte[targetStream.Length];
        _ = await targetStream.ReadAsync(readBack, 0, readBack.Length, CancellationToken.None);
        readBack.ShouldBe(content);

        last.ShouldNotBeNull();
        last!.Transferred.ShouldBe(content.LongLength);
        last.DataTotal.ShouldBe(content.LongLength);
    }

    [Test]
    [Arguments(2)]
    [Arguments(4)]
    public async Task ShouldPreserveBothFiles_WhenResumedDestinationExceedsSourceLength(int offset)
    {
        const string sourcePath = "/test/source-resume.bin";
        const string targetPath = "/test/target-resume.bin";
        byte[] content = [1, 2, 3, 4];
        byte[] preExisting = [1, 2, 3, 4, 5];
        var progress = new List<long>();

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(preExisting));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.LongLength,
            Progress = p => progress.Add(p.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(targetPath);
        progress.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(preExisting);
    }

    [Test]
    public async Task ExecuteAsync_ResumeFailsAndKeepsSource_WhenTargetShorterThanOffset()
    {
        var sourcePath = "/test/source-resume-short.bin";
        var targetPath = "/test/target-resume-short.bin";
        var content = CreateBytes(1_500_000);
        var offset = 1_000_000;

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            // On-disk target is shorter than the resume offset, so resuming is unsafe.
            fs.AddFile(targetPath, new MockFileData(CreateBytes(500_000)));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        var resultMessage = result.ToString();
        resultMessage.ShouldContain("exceeds on-disk file length");
        resultMessage.ShouldContain("cannot resume safely");
        resultMessage.ShouldContain(targetPath);

        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(content[..500_000]);
    }

    [Test]
    [Arguments(1_000_000)]
    [Arguments(3)]
    public async Task ExecuteAsync_ResumeReportsCumulativeProgressAboveOffset(int checkpoint)
    {
        var sourcePath = "/test/source-resume-progress.bin";
        var targetPath = "/test/target-resume-progress.bin";
        var content = CreateBytes(2_500_000); // multiple iterations
        const int offset = 1_000_000;

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(content.Take(offset).ToArray()));
        });

        var transferred = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = checkpoint,
            DataTotal = content.LongLength,
            Progress = p => transferred.Add(p.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();

        result.Errors.ShouldBeEmpty();
        transferred.ShouldBe(
            checkpoint == offset ? new long[] { 2_048_576, 2_500_000 } : [offset, 2_048_576, 2_500_000]
        );
        var file = Mock.Container.Resolve<IFile>();
        file.Exists(sourcePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    public async Task ExecuteAsync_CancellationStopsFurtherWrites_WhenCancelledBeforeStart()
    {
        var sourcePath = "/test/source-cancel.bin";
        var targetPath = "/test/target-cancel.bin";
        var content = CreateBytes(2_500_000);
        byte[] existing = [7, 8, 9];
        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(existing));
        });

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, cts.Token);

        result.IsCancelled.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        result.Errors.Count.ShouldBe(1);
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(existing);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExecuteAsync_CancellationRequestedInsideProgress_StopsAfterNextCheck(bool overwrite)
    {
        var sourcePath = "/test/source-cancel2.bin";
        var targetPath = "/test/target-cancel2.bin";
        var content = CreateBytes(2_500_000);
        byte[] original = [91, 92, 93];

        SetupFileSystem(fs =>
        {
            fs.AddFile(sourcePath, new MockFileData(content));
            if (overwrite)
                fs.AddFile(targetPath, new MockFileData(original));
        });

        using var cts = new CancellationTokenSource();
        Action cancel = cts.Cancel;
        var transferred = new List<long>();

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = progress =>
            {
                transferred.Add(progress.Transferred);
                cancel();
            },
        };

        var result = await Sut.ExecuteAsync(command, cts.Token);

        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        transferred.ShouldBe([1_048_576L]);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        if (overwrite)
            (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(original);
        else
            file.Exists(targetPath).ShouldBeFalse();
        file.FileSystem.Directory.GetFiles("/test").Length.ShouldBe(overwrite ? 2 : 1);
    }

    [Test]
    public async Task ExecuteAsync_ResumeCancellationMidWrite_PreservesSourceAndWrittenPrefix()
    {
        const string sourcePath = "/test/source-resume-cancel.bin";
        const string targetPath = "/test/target-resume-cancel.bin";
        var content = CreateBytes(2_500_000);
        const int offset = 1_000_000;

        SetupFileSystem(fs =>
        {
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(content[..offset]));
        });

        using var cts = new CancellationTokenSource();
        Action cancel = cts.Cancel;
        var transferred = new List<long>();

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.LongLength,
            Progress = progress =>
            {
                transferred.Add(progress.Transferred);
                cancel();
            },
        };

        var result = await Sut.ExecuteAsync(command, cts.Token);

        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var written = transferred.ShouldHaveSingleItem();
        written.ShouldBeGreaterThan(offset);
        written.ShouldBeLessThan(content.LongLength);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(content[..(int)written]);
    }

    [Test]
    [Arguments(524289)]
    [Arguments(524291)]
    public async Task ShouldKeepSourceAndReportVerifiedProgress_WhenCancelledBeforeAppending(int length)
    {
        const string sourcePath = "/test/source-ahead.bin";
        const string targetPath = "/test/target-ahead.bin";
        var content = CreateBytes(524291);
        var preExisting = content[..length];
        var progress = new List<MoveFileTransferProgressDTO>();
        using var cts = new CancellationTokenSource();
        Action cancel = cts.Cancel;

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(preExisting));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 3,
            DataTotal = content.LongLength,
            Progress = p =>
            {
                progress.Add(p);
                cancel();
            },
        };

        var result = await Sut.ExecuteAsync(command, cts.Token);

        result.IsCancelled.ShouldBeTrue();
        result.Errors.Count.ShouldBe(1);
        var verified = progress.ShouldHaveSingleItem();
        verified.Transferred.ShouldBe(length);
        verified.DataTotal.ShouldBe(content.Length);
        verified.FileTransferSpeed.ShouldBe(0);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(preExisting);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPreserveSourceAndExistingDestination_WhenDiskFillsDuringSecondWrite(bool overwrite)
    {
        const string source = "/test/source.bin";
        const string target = "/test/target.bin";
        const string stage = "/test/.first.new.reaptemp";
        var content = CreateBytes(1_048_579);
        byte[] original = [12, 34, 56];
        var fs = new MockFileSystem();
        fs.AddFile(source, new MockFileData(content));
        if (overwrite)
            fs.AddFile(target, new MockFileData(original));
        var failure = new IOException("No space left on device");
        var file = Mock.Mock<IFile>();
        file.SetupGet(x => x.FileSystem).Returns(fs);
        file.Setup(x => x.Exists(target)).Returns(overwrite);
        file.Setup(x => x.Exists(stage)).Returns(() => fs.File.Exists(stage));
        file.Setup(x => x.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            .Returns(() => fs.File.OpenRead(source));
        file.Setup(x => x.Open(It.IsAny<string>(), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            .Returns(
                (string path, FileMode mode, FileAccess access, FileShare share) =>
                {
                    var stream = new Mock<MockFileStream>(fs, path, mode, access, share, FileOptions.None)
                    {
                        CallBase = true,
                    };
                    stream.Setup(x => x.WriteAsync(It.IsAny<byte[]>(), 0, 3, CancellationToken)).ThrowsAsync(failure);
                    return stream.Object;
                }
            );
        file.Setup(x => x.Delete(It.IsAny<string>())).Callback<string>(fs.File.Delete);
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = source,
            TargetPath = target,
            StagingPath = overwrite ? null : stage,
            CurrentOffset = 0,
            DataTotal = content.Length,
            Progress = dto => progress.Add(dto.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        progress.ShouldBe([1_048_576L]);
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        fs.File.Exists(target).ShouldBe(overwrite);
        (await fs.File.ReadAllBytesAsync(overwrite ? target : stage, CancellationToken)).ShouldBe(
            overwrite ? original : content[..1_048_576]
        );
        fs.Directory.GetFiles("/test").Order().ShouldBe(new[] { source, overwrite ? target : stage }.Order());
        file.Verify(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
    }

    [Test]
    public async Task ShouldNotPublishShortStage_WhenLastProgressReportsAllBytes()
    {
        const string source = "/test/source.bin";
        const string target = "/test/target.bin";
        const string stage = "/test/.move.reaptemp";
        var content = CreateBytes(8);
        byte[] previous = [8, 7, 6, 5, 4, 3, 2, 1];
        var fs = new MockFileSystem();
        fs.AddFile(source, new MockFileData(content));
        fs.AddFile(target, new MockFileData(previous));
        var file = Mock.Mock<IFile>();
        file.SetupGet(x => x.FileSystem).Returns(fs);
        file.Setup(x => x.Exists(stage)).Returns(false);
        file.Setup(x => x.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            .Returns(() => fs.File.OpenRead(source));
        Stream? output = null;
        file.Setup(x => x.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            .Returns(() =>
            {
                var stream = fs.File.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                output = stream;
                return stream;
            });
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = source,
            TargetPath = target,
            StagingPath = stage,
            CurrentOffset = 0,
            DataTotal = content.Length,
            Progress = dto =>
            {
                progress.Add(dto.Transferred);
                output!.SetLength(7);
            },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Message.ShouldContain("Expected 8 bytes but transferred 7 bytes");
        error.Message.ShouldContain(stage);
        progress.ShouldBe([8L]);
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(previous);
        (await fs.File.ReadAllBytesAsync(stage, CancellationToken)).ShouldBe(content[..7]);
        file.Verify(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        file.Verify(x => x.Delete(It.IsAny<string>()), Times.Never());
    }

    [Test]
    public async Task ShouldPreserveBothFiles_WhenResumeTargetIsLocked()
    {
        const string source = "/test/source.bin";
        const string target = "/test/locked.bin";
        byte[] content = [10, 20, 30, 40];
        var prefix = content[..2];
        SetupFileSystem(fs =>
        {
            fs.AddFile(source, new MockFileData(content));
            fs.AddFile(target, new MockFileData(prefix));
        });
        var file = Mock.Container.Resolve<IFile>();
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = source,
            TargetPath = target,
            CurrentOffset = prefix.Length,
            DataTotal = content.Length,
            Progress = dto => progress.Add(dto.Transferred),
        };

        Result result;
        await using (file.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeAssignableTo<IOException>();
        progress.ShouldBeEmpty();
        (await file.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(prefix);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldPreserveSourceAndUnrelatedDestination_WhenFinalAtomicReplaceFails(bool taskOwnedStaging)
    {
        // The copy is written to a staging file, then atomically moved over an unrelated destination.
        // When that final move fails, neither the source nor the unrelated destination may be lost.
        // Task-owned staging (a stable path handed in by the caller) must survive for a later retry;
        // auto-generated staging is a throwaway and is cleaned up.
        const string source = "/test/source.bin";
        const string target = "/test/target.bin";
        const string staging = "/test/.staging.reaptemp";
        var content = CreateBytes(1024);
        byte[] unrelated = [12, 34, 56];
        var fs = new MockFileSystem();
        fs.AddDirectory("/test");
        fs.AddFile(source, new MockFileData(content));
        fs.AddFile(target, new MockFileData(unrelated));
        var failure = new IOException("Target file is locked");
        var file = Mock.Mock<IFile>();
        file.SetupGet(x => x.FileSystem).Returns(fs);
        file.Setup(x => x.Exists(It.IsAny<string>())).Returns((string p) => fs.File.Exists(p));
        file.Setup(x => x.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
            .Returns(
                (string p, FileMode mode, FileAccess access, FileShare share) => fs.File.Open(p, mode, access, share)
            );
        file.Setup(x => x.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>())).Throws(failure);
        file.Setup(x => x.Delete(It.IsAny<string>())).Callback((string p) => fs.File.Delete(p));
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = source,
            TargetPath = target,
            StagingPath = taskOwnedStaging ? staging : null,
            Overwrite = true,
            CurrentOffset = 0,
            DataTotal = content.Length,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>().Exception.ShouldBeSameAs(failure);
        (await fs.File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        (await fs.File.ReadAllBytesAsync(target, CancellationToken)).ShouldBe(unrelated);
        if (taskOwnedStaging)
            (await fs.File.ReadAllBytesAsync(staging, CancellationToken)).ShouldBe(content);
        else
            fs.Directory.GetFiles("/test").Order().ShouldBe(new[] { source, target }.Order());
    }

    [Test]
    public async Task ExecuteAsync_OpenTargetFails_ReturnsFailed()
    {
        var sourcePath = "/test/source-openfail.bin";
        var targetPath = "/test/target-openfail.bin";
        const string stage = "/test/.blocked.new.reaptemp";
        var content = CreateBytes(1024);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddDirectory(stage);
        });

        MoveFileTransferProgressDTO? last = null;
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            StagingPath = stage,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = p => last = p,
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().ShouldBeOfType<ExceptionalError>();
        last.ShouldBeNull();
        var fs = Mock.Container.Resolve<IFileSystem>();
        fs.Directory.Exists(stage).ShouldBeTrue();
        fs.File.Exists(targetPath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    public async Task ExecuteAsync_OpenSourceFails_ReturnsFailed()
    {
        var sourcePath = "/test/source-openfail2.bin";
        var targetPath = "/test/target-openfail2.bin";

        // Use MockFileSystem: ensure directory exists; do NOT create the source file.
        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = 100,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result
            .Errors.ShouldHaveSingleItem()
            .ShouldBeOfType<ExceptionalError>()
            .Exception.ShouldBeOfType<FileNotFoundException>();
        var fs = Mock.Container.Resolve<IFileSystem>();
        fs.File.Exists(sourcePath).ShouldBeFalse();
        (await fs.File.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBeEmpty();
    }

    [Test]
    public async Task ExecuteAsync_CurrentOffsetEqualsTotal_NoWritesAndOk()
    {
        var sourcePath = "/test/source-offset-eq.bin";
        var targetPath = "/test/target-offset-eq.bin";
        var content = CreateBytes(128 * 1024);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(content));
        });

        var progressCalled = false;
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = content.LongLength,
            DataTotal = content.LongLength,
            Progress = _ => progressCalled = true,
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        progressCalled.ShouldBeFalse();

        var file = Mock.Container.Resolve<IFile>();
        file.Exists(sourcePath).ShouldBeFalse();
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    [Arguments(0L, "/test/source.bin")]
    [Arguments(2L, "/test/./source.bin")]
    [Arguments(4L, "/test/source.bin")]
    public async Task ShouldPreserveSource_WhenDestinationResolvesToSource(long offset, string targetPath)
    {
        const string sourcePath = "/test/source.bin";
        byte[] content = [1, 2, 3, 4];
        SetupFileSystem(fs => fs.AddFile(sourcePath, new MockFileData(content)));
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.Length,
            Progress = p => progress.Add(p.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain("Cannot move a file onto itself");
        progress.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldNotWriteThroughLinkedResumeFile(bool staged)
    {
        if (OperatingSystem.IsWindows())
            Skip.Test("Creating symbolic links on Windows requires elevated privileges or developer mode");

        var root = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(root.FullName, "source");
            var original = Path.Combine(root.FullName, "old");
            var link = Path.Combine(root.FullName, staged ? ".stage.reaptemp" : "destination");
            byte[] content = [1, 2, 3, 4, 5, 6];
            byte[] previous = [1, 2, 3, 90, 91, 92];
            await File.WriteAllBytesAsync(source, content, CancellationToken);
            await File.WriteAllBytesAsync(original, previous, CancellationToken);
            File.CreateSymbolicLink(link, "old");
            var progress = new List<long>();
            var command = new MoveFileWithResumeCommand
            {
                SourcePath = source,
                TargetPath = staged ? original : link,
                StagingPath = staged ? link : null,
                CurrentOffset = 3,
                DataTotal = content.Length,
                Progress = dto => progress.Add(dto.Transferred),
            };
            var handler = new MoveFileWithResumeCommandHandler(
                Mock.Container.Resolve<ILogger>(),
                new System.IO.Abstractions.FileSystem().File
            );

            var result = await handler.ExecuteAsync(command, CancellationToken);

            result.IsFailed.ShouldBeTrue();
            result.IsCancelled.ShouldBeFalse();
            result
                .Errors.ShouldHaveSingleItem()
                .ShouldBeOfType<ExceptionalError>()
                .Exception.ShouldBeOfType<IOException>()
                .Message.ShouldContain(link);
            progress.ShouldBeEmpty();
            new FileInfo(link).LinkTarget.ShouldBe("old");
            (await File.ReadAllBytesAsync(original, CancellationToken)).ShouldBe(previous);
            (await File.ReadAllBytesAsync(source, CancellationToken)).ShouldBe(content);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments(-1L)]
    [Arguments(65546L)]
    public async Task ShouldPreserveBothFiles_WhenOffsetIsOutsideTransferRange(long transferredBytes)
    {
        // Arrange
        var sourcePath = "/test/source-offset-gt.bin";
        var targetPath = "/test/target-offset-gt.bin";
        var content = CreateBytes(64 * 1024);
        byte[] destination = [7, 9];

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(destination));
        });

        var progressCalled = false;
        var expectedBytes = content.LongLength;
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = transferredBytes,
            DataTotal = expectedBytes,
            Progress = _ => progressCalled = true,
        };

        // Act
        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        var resultMessage = result.ToString();
        resultMessage.ShouldContain("Move ended with a byte count mismatch");
        resultMessage.ShouldContain(expectedBytes.ToString());
        resultMessage.ShouldContain(transferredBytes.ToString());
        resultMessage.ShouldContain(sourcePath);
        resultMessage.ShouldContain(targetPath);
        progressCalled.ShouldBeFalse();

        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(destination);
    }

    [Test]
    public async Task ExecuteAsync_ProgressSpeedIsNonNegative()
    {
        var sourcePath = "/test/source-speed.bin";
        var targetPath = "/test/target-speed.bin";
        var content = CreateBytes(600 * 1024);

        var speeds = new List<long>();

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = p => speeds.Add(p.FileTransferSpeed),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
        speeds.Count.ShouldBeGreaterThan(0);
        speeds.ShouldAllBe(x => x >= 0);
    }

    [Test]
    public async Task ExecuteAsync_ProgressDataTotalMatchesCommand()
    {
        var sourcePath = "/test/source-datatotal.bin";
        var targetPath = "/test/target-datatotal.bin";
        var content = CreateBytes(123_456);

        var seenTotals = new HashSet<long>();

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = p => seenTotals.Add(p.DataTotal),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
        seenTotals.ShouldContain(content.LongLength);
    }

    [Test]
    public async Task ExecuteAsync_Success_DeletesSourceFileAfterCompletion()
    {
        var sourcePath = "/test/source-delete-success.bin";
        var targetPath = "/test/target-delete-success.bin";
        var content = CreateBytes(256 * 1024);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        file.Exists(sourcePath).ShouldBeFalse();
    }

    [Test]
    public async Task ExecuteAsync_Cancelled_DoesNotDeleteSourceFile()
    {
        var sourcePath = "/test/source-delete-cancel.bin";
        var targetPath = "/test/target-delete-cancel.bin";
        var content = CreateBytes(2_500_000);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData([]));
        });

        var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, cts.Token);

        result.IsCancelled.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        file.Exists(sourcePath).ShouldBeTrue();
    }

    [Test]
    public async Task ExecuteAsync_DeleteSourceFails_ReturnsFailed()
    {
        var sourcePath = "/test/source-delete-fail.bin";
        var targetPath = "/test/target-delete-fail.bin";

        var sourceContent = CreateBytes(1024);

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(sourceContent));
            fs.AddFile(targetPath, new MockFileData([]));
            fs.File.SetAttributes(sourcePath, FileAttributes.ReadOnly);
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = sourceContent.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);
        result.Errors.ShouldContain(x => x.Message == $"Failed to delete source file after move: {sourcePath}");
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(sourceContent);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(sourceContent);
    }

    [Test]
    [Arguments(3, 0)]
    [Arguments(9, 0)]
    [Arguments(3, 4)]
    [Arguments(3, 8)]
    [Arguments(9, 8)]
    public async Task ShouldPreserveBothFiles_WhenSourceLengthDisagreesWithTotal(int length, int offset)
    {
        const string sourcePath = "/test/source-mismatch.bin";
        const string targetPath = "/test/target-mismatch.bin";
        var content = CreateBytes(length);
        var destination = CreateBytes(10);
        SetupFileSystem(fs =>
        {
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(destination));
        });
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = 8,
            Progress = p => progress.Add(p.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Message.ShouldContain("byte count mismatch");
        error.Message.ShouldContain(sourcePath);
        error.Message.ShouldContain(targetPath);
        progress.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(destination);
    }

    [Test]
    [Arguments(3, 3, 0)]
    [Arguments(3, 10, 2)]
    [Arguments(3, 10, 3)]
    [Arguments(3, 524289, 524288)]
    [Arguments(3, 524291, 524290)]
    [Arguments(524289, 524289, 524288)]
    [Arguments(524291, 524291, 524290)]
    public async Task ShouldPreserveBothFiles_WhenResumePrefixDiffers(int offset, int targetLength, int mismatch)
    {
        const string sourcePath = "/test/source-prefix.bin";
        const string targetPath = "/test/target-prefix.bin";
        var content = CreateBytes(524291);
        var destination = content[..targetLength];
        destination[mismatch] ^= 0xff;
        SetupFileSystem(fs =>
        {
            fs.AddFile(sourcePath, new MockFileData(content));
            fs.AddFile(targetPath, new MockFileData(destination));
        });
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = offset,
            DataTotal = content.Length,
            Progress = p => progress.Add(p.Transferred),
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(targetPath);
        progress.ShouldBeEmpty();
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(content);
        (await file.ReadAllBytesAsync(targetPath, CancellationToken)).ShouldBe(destination);
    }

    [Test]
    [Arguments(3)]
    [Arguments(9)]
    public async Task ShouldNotDeleteChangedSource_WhenLengthChangesAfterLastWrite(int changedLength)
    {
        const string sourcePath = "/test/source-changing.bin";
        const string targetPath = "/test/target-changing.bin";
        var content = CreateBytes(8);
        var changed = CreateBytes(changedLength);
        var source = new MockFileData(content);
        SetupFileSystem(fs => fs.AddFile(sourcePath, source));
        var progress = new List<long>();
        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = content.Length,
            Progress = p =>
            {
                progress.Add(p.Transferred);
                source.Contents = changed;
            },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken);

        result.IsFailed.ShouldBeTrue();
        result.IsCancelled.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().Message.ShouldContain(sourcePath);
        progress.ShouldBe([8L]);
        var file = Mock.Container.Resolve<IFile>();
        (await file.ReadAllBytesAsync(sourcePath, CancellationToken)).ShouldBe(changed);
        file.Exists(targetPath).ShouldBeFalse();
        file.FileSystem.Directory.GetFiles("/test").ShouldBe([sourcePath]);
    }

    [Test]
    public async Task ShouldTruncateStaleDestinationContent_WhenFreshStart()
    {
        // Verifies that a restart (currentOffset = 0) with a pre-existing destination from a previous
        // run is fully replaced by the new source, leaving no stale bytes beyond the new content.
        var sourcePath = "/test/source-truncate.bin";
        var targetPath = "/test/target-truncate.bin";

        var newContent = CreateBytes(100 * 1024); // 100 KB new download
        var staleContent = CreateBytes(200 * 1024); // 200 KB stale destination from previous run

        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            fs.AddFile(sourcePath, new MockFileData(newContent));
            fs.AddFile(targetPath, new MockFileData(staleContent));
        });

        var command = new MoveFileWithResumeCommand
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = newContent.LongLength,
            Progress = _ => { },
        };

        var result = await Sut.ExecuteAsync(command, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();

        var file = Mock.Container.Resolve<IFile>();
        await using var targetStream = file.Open(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var readBack = new byte[targetStream.Length];
        _ = await targetStream.ReadAsync(readBack, 0, readBack.Length, CancellationToken.None);

        // Destination must be exactly the new content — no leftover stale bytes.
        readBack.Length.ShouldBe(newContent.Length);
        readBack.ShouldBe(newContent);
    }

    [Test]
    public async Task ShouldAvoidAllocatingALargeBufferPerSmallMove()
    {
        // Arrange
        const int copies = 8;
        byte[] contents = [1, 2, 3];
        var commands = Enumerable
            .Range(0, copies + 1)
            .Select(index => new MoveFileWithResumeCommand
            {
                SourcePath = $"/test/source-{index}.bin",
                TargetPath = $"/test/target-{index}.bin",
                CurrentOffset = 0,
                DataTotal = contents.Length,
                Progress = _ => { },
            })
            .ToArray();
        SetupFileSystem(fs =>
        {
            fs.AddDirectory("/test");
            foreach (var command in commands)
                fs.AddFile(command.SourcePath, new MockFileData(contents));
        });
        var handler = Sut;
        var file = Mock.Container.Resolve<IFile>();
        (await handler.ExecuteAsync(commands[0], CancellationToken.None)).IsSuccess.ShouldBeTrue();

        // Act: verify the in-memory I/O completed synchronously so the count covers the whole copy.
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var operations = new Task<Result>[copies];
        for (var index = 0; index < copies; index++)
            operations[index] = handler.ExecuteAsync(commands[index + 1], CancellationToken.None);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        // Assert
        operations.ShouldAllBe(operation => operation.IsCompletedSuccessfully);
        (await Task.WhenAll(operations)).ShouldAllBe(result => result.IsSuccess && result.Errors.Count == 0);
        allocated.ShouldBeLessThan(4L * 1024 * 1024);
        foreach (var command in commands.Skip(1))
        {
            (await file.ReadAllBytesAsync(command.TargetPath, CancellationToken.None)).ShouldBe(contents);
            file.Exists(command.SourcePath).ShouldBeFalse();
        }
    }
}

public class MoveFileWithResumeValidatorUnitTests
{
    private static MoveFileWithResumeCommand CreateCommand(
        string sourcePath = "/src",
        string targetPath = "/dst",
        long dataTotal = 100
    ) =>
        new()
        {
            SourcePath = sourcePath,
            TargetPath = targetPath,
            CurrentOffset = 0,
            DataTotal = dataTotal,
            Progress = _ => { },
        };

    [Test]
    public void ShouldRejectNegativeResumeOffset()
    {
        var result = new MoveFileWithResumeValidator().Validate(CreateCommand() with { CurrentOffset = -1 });

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe(nameof(MoveFileWithResumeCommand.CurrentOffset));
    }

    [Test]
    public void ShouldBeValid_WhenAllFieldsArePresent()
    {
        var result = new MoveFileWithResumeValidator().Validate(CreateCommand());

        result.IsValid.ShouldBeTrue();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public void ShouldReject_WhenSourcePathIsEmpty(string sourcePath)
    {
        var result = new MoveFileWithResumeValidator().Validate(CreateCommand(sourcePath: sourcePath));

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(error => error.PropertyName).ShouldContain("SourcePath");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public void ShouldReject_WhenTargetPathIsEmpty(string targetPath)
    {
        var result = new MoveFileWithResumeValidator().Validate(CreateCommand(targetPath: targetPath));

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(error => error.PropertyName).ShouldContain("TargetPath");
    }

    [Test]
    [Arguments(0L)]
    [Arguments(-1L)]
    public void ShouldReject_WhenDataTotalIsNotPositive(long dataTotal)
    {
        var result = new MoveFileWithResumeValidator().Validate(CreateCommand(dataTotal: dataTotal));

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(error => error.PropertyName).ShouldContain("DataTotal");
    }
}
