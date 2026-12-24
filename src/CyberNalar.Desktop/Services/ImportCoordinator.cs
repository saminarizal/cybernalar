using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Imports;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Imports;
using CyberNalar.Domain;
using CyberNalar.Domain.Imports;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Desktop.Services;

/// <summary>
/// Menjalankan antrean impor di luar siklus hidup halaman (Figma 11: "Anda bisa meninggalkan layar ini; proses
/// tetap berjalan"). Berkas diproses berurutan; pembatalan menghentikan berkas berjalan dan sisa antrean.
/// </summary>
public sealed partial class ImportCoordinator(ImportService imports, NotificationService notifications, ILogger<ImportCoordinator> logger) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<ImportFileViewModel> Files { get; } = [];
    public ObservableCollection<ImportLogLine> Log { get; } = [];
    public ObservableCollection<ImportStepViewModel> Steps { get; } =
    [
        new(1, "reading", "Reading"),
        new(2, "validating", "Schema validation"),
        new(3, "normalizing", "Normalization"),
        new(4, "correlating", "Correlation"),
        new(5, "saving", "Save & deduplicate"),
    ];

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _hasRun;
    [ObservableProperty] private string? _assessmentId;
    [ObservableProperty] private string? _projectId;
    [ObservableProperty] private string _assessmentName = string.Empty;
    [ObservableProperty] private string _stageText = string.Empty;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _summary = string.Empty;

    public async Task RunAsync(string assessmentId, string projectId, string assessmentName, string assetId, IReadOnlyList<ImportFileViewModel> files, string expectedFormat, string? pathBase)
    {
        if (IsRunning)
        {
            throw new DomainRuleException("Another import is still running. Wait for it or cancel it first.");
        }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        AssessmentId = assessmentId;
        ProjectId = projectId;
        AssessmentName = assessmentName;
        Files.Clear();
        Log.Clear();
        foreach (var file in files)
        {
            file.State = ImportFileState.Queued;
            Files.Add(file);
        }
        IsRunning = true;
        HasRun = true;
        int completed = 0, failed = 0, newFindings = 0, merged = 0, quarantined = 0;
        try
        {
            foreach (var file in Files)
            {
                if (token.IsCancellationRequested)
                {
                    file.State = ImportFileState.Cancelled;
                    continue;
                }
                ResetSteps();
                file.State = ImportFileState.Running;
                Write("INFO", $"Reading {file.Name} ({ImportFileViewModel.FormatSize(file.SizeBytes)}) · sha256 {Labels.ShortHash(file.Sha256)}");
                var progress = new Progress<ImportProgress>(p => OnProgress(file, p));
                try
                {
                    var outcome = await imports.ImportAsync(new ImportCommand(assessmentId, assetId, file.Path, expectedFormat, pathBase), progress, token).ConfigureAwait(true);
                    OnCompleted(file, outcome);
                    completed++;
                    newFindings += outcome.NewFindingCount;
                    merged += outcome.MergedFindingCount;
                    quarantined += outcome.QuarantinedCount;
                }
                catch (OperationCanceledException)
                {
                    file.State = ImportFileState.Cancelled;
                    file.Detail = "Cancelled; recorded in the assessment history.";
                    Write("WARN", $"{file.Name} cancelled.");
                }
                catch (Exception ex) when (ex is DomainRuleException or ImportFailedException or IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    file.State = ImportFileState.Failed;
                    file.Detail = ex.Message;
                    failed++;
                    Write("ERROR", $"{file.Name}: {ex.Message}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogUnexpected(ex);
                    file.State = ImportFileState.Failed;
                    file.Detail = "Unexpected error; details are recorded in the application log.";
                    failed++;
                    Write("ERROR", $"{file.Name}: unexpected error.");
                }
            }
        }
        finally
        {
            IsRunning = false;
        }
        Summary = string.Create(CultureInfo.InvariantCulture,
            $"{Counted.Of(completed, "file")} imported, {failed} failed · {newFindings} new findings, {merged} merged, {quarantined} out-of-scope results");
        Write("INFO", Summary);
        if (failed == 0 && completed > 0)
        {
            notifications.Success($"Import complete: {newFindings} new findings, {merged} merged with existing findings.");
        }
        else if (failed > 0)
        {
            notifications.Error($"{Counted.Of(failed, "file")} failed to import. See the import log.");
        }
    }

    public void Cancel()
    {
        if (IsRunning)
        {
            _cts?.Cancel();
            Write("WARN", "Cancellation requested.");
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private void ResetSteps()
    {
        foreach (var step in Steps)
        {
            step.State = 0;
            step.Caption = "—";
        }
        Percent = 0;
        StageText = ImportFileViewModel.StageLabel("reading");
        ProgressText = string.Empty;
    }

    private void OnProgress(ImportFileViewModel file, ImportProgress p)
    {
        file.Stage = p.Stage;
        var index = Steps.ToList().FindIndex(s => s.Key == p.Stage);
        if (index >= 0)
        {
            for (var i = 0; i < Steps.Count; i++)
            {
                Steps[i].State = i < index ? 2 : i == index ? 1 : Steps[i].State == 2 ? 2 : 0;
            }
            Steps[index].Caption = p.Total is { } total and > 0 ? $"{p.Done} / {total}" : p.Done > 0 ? p.Done.ToString(CultureInfo.InvariantCulture) : "running";
        }
        StageText = ImportFileViewModel.StageLabel(p.Stage);
        // Persentase hanya bila engine melaporkan total; tahap tanpa total tidak diberi angka palsu.
        Percent = p.Total is { } t and > 0 ? Math.Clamp(100.0 * p.Done / t, 0, 100) : Percent;
        ProgressText = p.Total is { } tt and > 0 ? $"{p.Done} of {Counted.Of(tt, "result")}" : string.Empty;
        if (p.Stage is "validating" or "normalizing" or "correlating" or "saving" && Log.LastOrDefault()?.Message != $"{file.Name}: {StageText}")
        {
            Write("INFO", $"{file.Name}: {StageText}");
        }
    }

    private void OnCompleted(ImportFileViewModel file, ImportOutcome outcome)
    {
        foreach (var step in Steps)
        {
            step.State = 2;
        }
        Percent = 100;
        file.Outcome = outcome;
        file.FormatText = ImportFileViewModel.FormatLabel(outcome.DetectedFormat);
        file.LevelText = $"Level {outcome.SupportLevel}";
        file.LevelHint = SupportLevels.Describe(outcome.SupportLevel);
        file.State = ImportFileState.Completed;
        file.Detail = $"{Counted.Of(outcome.RawCount, "result")} · {outcome.NewFindingCount} new findings · {outcome.MergedFindingCount} merged · {outcome.QuarantinedCount} out of scope";
        Write("INFO", $"Tool: {outcome.ToolName ?? "?"} {outcome.ToolVersion ?? ""} · format {file.FormatText} · {file.LevelText}".Trim());
        if (outcome.QuarantinedCount > 0)
        {
            Write("WARN", $"{outcome.QuarantinedCount} out-of-scope results → quarantined/excluded");
        }
        foreach (var warning in outcome.Warnings)
        {
            Write("WARN", warning);
        }
        Write("INFO", $"Done: {file.Detail}");
    }

    private void Write(string level, string message) => Log.Add(new ImportLogLine(DateTimeOffset.Now, level, message));

    [LoggerMessage(Level = LogLevel.Error, Message = "The import failed unexpectedly")]
    private partial void LogUnexpected(Exception ex);
}
