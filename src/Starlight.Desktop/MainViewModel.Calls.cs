using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReactiveUI;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    public sealed record CallEntry(string Name, bool Outgoing, DateTimeOffset Started, string Result, int? Seconds)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public string Direction => Outgoing ? "↗  Исходящий" : "↙  Входящий";
        [System.Text.Json.Serialization.JsonIgnore]
        public string Date => Started.ToLocalTime().ToString("dd.MM.yyyy  HH:mm");
        [System.Text.Json.Serialization.JsonIgnore]
        public string Detail => Seconds is int time ? $"{Result} · {TimeSpan.FromSeconds(time):hh\\:mm\\:ss}" : Result;
        [System.Text.Json.Serialization.JsonIgnore]
        public string Tint => Result is "Пропущенный вызов" or "Нет ответа" ? "#F6A995" : "#B6CFC3";
    }
    public ObservableCollection<CallEntry> CallHistory { get; } = [];
    public bool HasHistory => CallHistory.Count != 0;
    private string? CallFile => social.Session is { } user && social.BaseUri != null
        ? Path.Combine(paths.Config,"calls",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(social.BaseUri.AbsoluteUri + "|" + user.Id))) + ".json") : null;
    private Task writingCalls = Task.CompletedTask;
    private void LoadCalls()
    {
        CallHistory.Clear();
        try
        {
            if (CallFile is { } file && File.Exists(file))
                foreach (var item in (JsonSerializer.Deserialize<CallEntry[]>(File.ReadAllText(file),JsonStore.Options) ?? []).Take(100))
                    CallHistory.Add(item);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        { FriendActionStatus = "Не удалось открыть историю звонков."; }
        this.RaisePropertyChanged(nameof(HasHistory));
    }
    private void RecordCall(CallState finished,string result)
    {
        if (CallFile is not { } path) return;
        int? duration = finished.Answered is { } time ? Math.Max(0,(int)(DateTimeOffset.UtcNow - time).TotalSeconds) : null;
        var entry = new CallEntry(finished.Name,finished.Caller,finished.Started,result,duration);
        CallHistory.Insert(0,entry);
        while (CallHistory.Count > 100) CallHistory.RemoveAt(CallHistory.Count - 1);
        this.RaisePropertyChanged(nameof(HasHistory));
        writingCalls = SaveCallsAsync(writingCalls,path,CallHistory.ToArray());
    }
    private async Task SaveCallsAsync(Task previous,string path,CallEntry[] entries)
    {
        await previous;
        try { await JsonStore.WriteAsync(path,entries); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { FriendActionStatus = "Не удалось сохранить историю звонков."; }
    }
}
