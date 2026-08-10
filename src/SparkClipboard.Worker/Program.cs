using SparkClipboard.Background.Clipboard;
using SparkClipboard.Background.Config;
using SparkClipboard.Background.Files;
using SparkClipboard.Core.Caching;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Logging;
using SparkClipboard.Core.Services;
using SparkClipboard.Platform.Windows.Clipboard;
using SparkClipboard.Platform.Windows.Native;
using SparkClipboard.Platform.Windows.SourceApplications;
using SparkClipboard.Platform.Windows.Files;
using SparkClipboard.Storage;
using Microsoft.Extensions.Logging;
using SparkClipboard.Worker.Ipc;

namespace SparkClipboard.Worker;

public static class Program
{
    private static CancellationTokenSource? _shutdown;

    public static int Main(string[] args)
    {
        var loggingOptions = WorkerLoggingOptions.Parse(args);
        WorkerIpcOptions ipcOptions;
        try { ipcOptions = WorkerIpcOptions.Parse(loggingOptions.WorkerArguments); }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        using var loggerFactory = WorkerLogging.CreateFactory(
            new LoggingOptions(loggingOptions.ConsoleEnabled, loggingOptions.MinimumLevel));
        var logger = loggerFactory.CreateLogger(typeof(Program).FullName!);
        using var singleInstance = WorkerSingleInstance.TryAcquire(ipcOptions.PipeName);
        if (singleInstance is null)
        {
            logger.LogInformation("A Worker already owns pipe {PipeName}; exiting with the documented single-instance code.", ipcOptions.PipeName);
            return 17;
        }
        using var shutdown = new CancellationTokenSource();
        _shutdown = shutdown;
        var stopped = new ManualResetEventSlim();
        Exception? fatal = null;

        var workerThread = new Thread(() =>
        {
            try
            {
                Run(loggingOptions.WorkerArguments, ipcOptions, shutdown.Token, loggerFactory);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                fatal = ex;
            }
            finally
            {
                stopped.Set();
            }
        })
        {
            IsBackground = false,
            Name = "SparkClipboard Worker STA"
        };
        workerThread.SetApartmentState(ApartmentState.STA);
        workerThread.Start();
        stopped.Wait();

        if (fatal is null)
        {
            return 0;
        }

        logger.LogCritical(fatal, "Worker terminated unexpectedly.");
        return 1;
    }

    private static void Run(string[] args, WorkerIpcOptions ipcOptions, CancellationToken cancellationToken, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(typeof(Program).FullName!);
        var paths = WorkerPaths.Create(args);
        var dryRun = args.Any(arg => string.Equals(arg, "--dry-run", StringComparison.OrdinalIgnoreCase));
        using var messageWindow = new NativeMessageWindow(postQuitMessageOnDestroy: true);
        using var monitor = new WindowsClipboardMonitor(messageWindow);
        var clipboard = new WindowsClipboardGateway(logger: loggerFactory.CreateLogger<WindowsClipboardGateway>());
        ClipboardSnapshotCaptureCoordinator? coordinator = null;
        CancellationTokenSource? cleanupCancellation = null;
        Task? cleanupTask = null;
        NamedPipeJsonServer? ipcServer = null;
        ConsoleCancelEventHandler? cancelHandler = null;

        try
        {
            logger.LogInformation("Starting SparkClipboard Worker. Data directory: {DataDirectory}; database: {DatabasePath}; recovery directory: {RecoveryDirectory}",
                paths.RootDirectory, paths.DatabasePath, paths.DragFilesDirectory);

            var configService = new CachedConfigService(
                new SqliteConfigService(paths.ConfigDatabasePath),
                new MemoryCacheStore<ConfigEntry>(new CacheOptions
                {
                    Kind = CacheDataKind.Mutable,
                    Capacity = 256,
                    Ttl = TimeSpan.FromSeconds(10)
                }));
            configService.InitializeAsync(cancellationToken).GetAwaiter().GetResult();
            configService.PrewarmAsync(cancellationToken).GetAwaiter().GetResult();
            var maxHistoryItems = int.TryParse(
                configService.GetAsync(ConfigKeys.HistoryMaxItems, cancellationToken).GetAwaiter().GetResult(),
                out var configuredMaxHistoryItems)
                ? configuredMaxHistoryItems
                : 500;

            var sqliteStore = new CachedClipStore(
                new DittoClipboardStore(new SqliteStorageOptions
                {
                    DatabasePath = paths.DatabasePath,
                    ResourceDirectory = Path.Combine(paths.RootDirectory, "resources")
                }, loggerFactory.CreateLogger<DittoClipboardStore>()),
                new MemoryCacheStore<SourceApplicationDetails>(new CacheOptions
                {
                    Kind = CacheDataKind.Mutable,
                    Capacity = 512,
                    Ttl = TimeSpan.FromMinutes(5)
                }));
            sqliteStore.InitializeAsync(cancellationToken).GetAwaiter().GetResult();
            var clips = new ClipboardClipService(sqliteStore);
            var resources = new CachedResourceService(
                new WorkerClipboardResourceService(Path.Combine(paths.RootDirectory, "resources")),
                new MemoryCacheStore<WorkerPngResource>(new CacheOptions
                {
                    Kind = CacheDataKind.Immutable,
                    Capacity = 4096,
                    MaxTotalBytes = 128L * 1024 * 1024,
                    SizeProvider = value => value is WorkerPngResource resource
                        ? 16 + (resource.DataBase64.Length * 3L) / 4
                        : 0
                }));
            var fileIcons = new FileIconResolver(sqliteStore, new WindowsShellFileIconProvider(), resources);
            using var presentationPolicy = new ConfigClipboardPresentationPolicy(configService);
            presentationPolicy.InitializeAsync(cancellationToken).GetAwaiter().GetResult();
            var history = new ClipboardHistoryQueryService(sqliteStore, resources, presentationPolicy);

            coordinator = new ClipboardSnapshotCaptureCoordinator(
                monitor,
                clipboard,
                clips,
                configService,
                loggerFactory.CreateLogger<ClipboardSnapshotCaptureCoordinator>(),
                new WindowsClipboardOwnerSourceApplicationDetector(),
                new WindowsSourceApplicationIconProvider());

            coordinator.StartAsync(cancellationToken).GetAwaiter().GetResult();
            logger.LogInformation(coordinator.IsPaused
                ? "Clipboard monitoring is paused by settings."
                : "Clipboard monitoring started.");

            if (!dryRun)
            {
                ipcServer = new NamedPipeJsonServer(
                    ipcOptions,
                    history,
                    new WorkerClipActionService(
                        sqliteStore,
                        clips,
                        clipboard,
                        paths.DragFilesDirectory,
                        loggerFactory.CreateLogger<WorkerClipActionService>()),
                    resources,
                    fileIcons,
                    loggerFactory.CreateLogger<NamedPipeJsonServer>(),
                    new AppearanceConfigurationService(configService),
                    new ClipboardNavigationConfigurationService(configService),
                    new InputConfigurationService(configService, new ClipboardNavigationConfigurationService(configService)),
                    new ClipboardPresentationConfigurationService(configService),
                    configService);
                ipcServer.Start(cancellationToken);
                coordinator.ClipCaptured += (_, captured) =>
                {
                    var clipId = captured.Clip.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    _ = ipcServer.PublishAsync("clipboard.changed", new { id = clipId });
                    _ = ipcServer.PublishCommittedAsync(clipId);
                };
            }

            var cleanup = new ClipboardMaintenanceService(sqliteStore, loggerFactory.CreateLogger<ClipboardMaintenanceService>());
            var cleanupResult = cleanup.CleanupAsync(maxHistoryItems, cancellationToken: cancellationToken).GetAwaiter().GetResult();
            logger.LogInformation("Initial cleanup: queued={QueuedCount}, deleted={DeletedCount}",
                cleanupResult.QueuedClipDeletions, cleanupResult.DeletedClipPayloadSets);

            if (dryRun)
            {
                logger.LogInformation("Dry run completed.");
                return;
            }

            var shutdown = _shutdown ?? throw new InvalidOperationException("Shutdown token source is not initialized.");
            cleanupCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            cleanupTask = Task.Run(() => RunCleanupLoopAsync(cleanup, configService, loggerFactory.CreateLogger("SparkClipboard.Worker.Maintenance"), cleanupCancellation.Token), CancellationToken.None);
            if (ipcOptions.ParentProcessId is { } parentProcessId)
            {
                _ = Task.Run(() => StopWhenParentExitsAsync(parentProcessId, shutdown, messageWindow, logger), CancellationToken.None);
            }

            cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                logger.LogInformation("Stopping Worker.");
                shutdown.Cancel();
                messageWindow.RequestClose();
            };
            Console.CancelKeyPress += cancelHandler;
            NativeMessageWindow.RunMessageLoop();
        }
        finally
        {
            if (cancelHandler is not null)
            {
                Console.CancelKeyPress -= cancelHandler;
            }

            cleanupCancellation?.Cancel();
            if (cleanupTask is not null)
            {
                try
                {
                    cleanupTask.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                }
            }

            cleanupCancellation?.Dispose();
            ipcServer?.Dispose();
            coordinator?.Dispose();
            clipboard.Dispose();
        }
    }

    private static async Task RunCleanupLoopAsync(
        ClipboardMaintenanceService cleanup,
        IConfigService config,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                var maxItems = int.TryParse(await config.GetAsync(ConfigKeys.HistoryMaxItems, cancellationToken), out var configuredMax)
                    ? configuredMax
                    : 500;
                var result = await cleanup.CleanupAsync(maxItems, cancellationToken: cancellationToken);
                if (result.QueuedClipDeletions > 0 || result.DeletedClipPayloadSets > 0)
                {
                    logger.LogInformation("Cleanup: queued={QueuedCount}, deleted={DeletedCount}",
                        result.QueuedClipDeletions, result.DeletedClipPayloadSets);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Periodic Clip maintenance failed.");
            }
        }
    }

    private static async Task StopWhenParentExitsAsync(int parentProcessId, CancellationTokenSource shutdown, NativeMessageWindow messageWindow, ILogger logger)
    {
        try
        {
            using var parent = System.Diagnostics.Process.GetProcessById(parentProcessId);
            while (!shutdown.IsCancellationRequested && !parent.HasExited)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), shutdown.Token);
            }
            if (!shutdown.IsCancellationRequested)
            {
                logger.LogInformation("Parent process {ParentProcessId} exited; stopping Worker.", parentProcessId);
                shutdown.Cancel();
                messageWindow.RequestClose();
            }
        }
        catch (ArgumentException)
        {
            logger.LogInformation("Parent process {ParentProcessId} was not found; stopping Worker.", parentProcessId);
            shutdown.Cancel();
            messageWindow.RequestClose();
        }
        catch (OperationCanceledException) { }
    }
}
