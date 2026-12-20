using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Imports;
using CyberNalar.Domain;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Desktop.Services;

/// <summary>
/// Menjalankan aksi UI: aturan domain dan masalah berkas tampil sebagai pesan yang dapat ditindaklanjuti;
/// kesalahan lain dicatat lengkap di log dan pengguna mendapat pesan umum tanpa detail teknis.
/// </summary>
public sealed partial class UiErrorHandler(NotificationService notifications, ILogger<UiErrorHandler> logger)
{
    public async Task<bool> RunAsync(Func<Task> action, string? successMessage = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await action().ConfigureAwait(true);
            if (successMessage is not null)
            {
                notifications.Success(successMessage);
            }
            return true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            notifications.Error(ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnexpected(ex);
            notifications.Error("Terjadi kesalahan tak terduga. Detailnya tercatat di log aplikasi.");
            return false;
        }
    }

    public static bool IsExpected(Exception ex) =>
        ex is DomainRuleException or ImportFailedException or NotFoundException or InvalidDataException or FileNotFoundException or UnauthorizedAccessException
        or CyberNalar.Application.Ai.AiOperationException;

    public void ReportUnhandled(Exception ex) => LogUnhandled(ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Kesalahan tak terduga pada aksi UI")]
    private partial void LogUnexpected(Exception ex);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Exception tidak tertangani")]
    private partial void LogUnhandled(Exception ex);
}
