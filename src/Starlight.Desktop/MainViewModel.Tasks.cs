using System.Collections.ObjectModel;
using ReactiveUI;
using Serilog;
using Starlight.Domain;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    [Flags]
    private enum Work
    {
        None = 0, Game = 1, Accounts = 2, Server = 4, Packs = 8, Mods = 16, Settings = 32,
        Versions = 64, Updates = 128, Service = 256, Sharing = 512, Runtime = 1024, All = int.MaxValue
    }
    public sealed class LauncherJob(string title, CancellationTokenSource source)
    {
        public string Title { get; } = title;
        internal CancellationTokenSource Source { get; } = source;
        internal string Message { get; set; } = title;
        internal double Percent { get; set; }
        internal TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override string ToString() => Title;
    }
    public ObservableCollection<LauncherJob> Jobs { get; } = [];
    private readonly Dictionary<LauncherJob,Work> activeJobs = [];
    private readonly AsyncLocal<LauncherJob?> currentJob = new();
    private LauncherJob? selectedJob;
    public LauncherJob? SelectedJob
    {
        get => selectedJob;
        set
        {
            this.RaiseAndSetIfChanged(ref selectedJob, value);
            if (value != null) { Status = value.Message; Progress = value.Percent; }
        }
    }
    public string JobCount => $"Задачи · {Jobs.Count}";
    private AsyncCommand Command(string title, Work access, Func<CancellationToken,Task> action)
        => new(() => RunAsync(action,title,access));
    private async Task RunAsync(Func<CancellationToken, Task> action,string title,Work access)
    {
        if (disposed) return;
        var conflict = activeJobs.FirstOrDefault(pair =>
            access == Work.All || pair.Value == Work.All || (pair.Value & access) != 0);
        if (conflict.Key != null)
        {
            Status = $"Сначала завершите задачу «{conflict.Key.Title}».";
            return;
        }
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var job = new LauncherJob(title,source);
        var prior = currentJob.Value; currentJob.Value = job;
        activeJobs.Add(job,access);
        Jobs.Add(job); SelectedJob = job; Busy = true;
        this.RaisePropertyChanged(nameof(JobCount));
        string? error = null;
        try { await action(source.Token); }
        catch (OperationCanceledException) { error = title + " · отменено"; }
        catch (System.Security.Cryptography.CryptographicException e) { error = "Ошибка проверки защиты · " + e.Message; }
        catch (Exception e)
        {
            error = e.Message; AppendLog(e.GetType().Name + ": " + e.Message);
            Log.Warning("Operation failed: {Type}",e.GetType().Name);
        }
        finally
        {
            currentJob.Value = prior;
            var switchJob = SelectedJob == job;
            activeJobs.Remove(job); Jobs.Remove(job);
            Busy = Jobs.Count != 0;
            this.RaisePropertyChanged(nameof(JobCount));
            if (switchJob || SelectedJob == null) SelectedJob = Jobs.LastOrDefault();
            if (!Busy) { Progress = error == null ? 100 : 0; Status = title + " · готово"; }
            if (error != null) Status = error;
            job.Done.TrySetResult();
        }
    }
    private IProgress<TransferProgress> Report()
    {
        var job = currentJob.Value;
        return new Progress<TransferProgress>(p => {
            if (job == null || !activeJobs.ContainsKey(job)) return;
            job.Percent = p.Percent; job.Message = p.Message;
            if (job == SelectedJob) { Progress = p.Percent; Status = p.Message; }
        });
    }
}
