using System.Reactive.Concurrency;
using System.Reactive.Linq;
using Gml.Client.Interfaces;

namespace Gml.Client;

// The view subscribes to one scheduled sequence so stage and counter updates cannot overtake each other.
public sealed class LaunchProgress
{
    public LaunchStage? Stage { get; private set; }
    public bool IsProcessing { get; private set; }
    public int? Maximum { get; private set; }
    public int? Loaded { get; private set; }
    public int? Percentage { get; private set; }
    public string VisiblePercentage => IsProcessing && Percentage.HasValue ? $"{Percentage}%" : string.Empty;
    public string? VisibleCount => IsProcessing && Maximum.HasValue && Loaded.HasValue
        ? $"{Loaded}/{Maximum}" : null;

    public async Task RunAsync(IGmlClientManager manager, IScheduler scheduler, Action<LaunchProgress> render,
        Func<Task> launch)
    {
        IsProcessing = true;
        render(this);
        var updates = Observable.Merge(
                manager.Gameloader.StageChanged.Select(stage => (Action)(() =>
                {
                    Stage = stage;
                    if (stage == LaunchStage.Running)
                        IsProcessing = false;
                })),
                manager.MaxFileCount.Select(value => (Action)(() => Maximum = value)),
                manager.LoadedFilesCount.Select(value => (Action)(() => Loaded = value)),
                manager.ProgressChanged.Select(value => (Action)(() => Percentage = value)))
            .ObserveOn(scheduler)
            .Subscribe(update =>
            {
                update();
                render(this);
            });
        try
        {
            await launch();
        }
        finally
        {
            updates.Dispose();
            IsProcessing = false;
            Stage = null;
            Maximum = Loaded = Percentage = null;
            render(this);
        }
    }
}
