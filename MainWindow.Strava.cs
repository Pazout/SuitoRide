using System.Windows;
using System.Windows.Threading;

namespace SuitoRide;

public partial class MainWindow
{
    readonly StravaService strava = new();
    Task stravaUploads = Task.CompletedTask;
    bool HasPendingRideWork => !ridePhotoSaves.IsCompleted || !stravaUploads.IsCompleted;

    void QueueStravaUpload(RideRecord ride)
    {
        if (!StravaService.IsAutomaticCandidate(ride) || !strava.AutoUploadEnabled) return;
        stravaUploads = Task.WhenAll(stravaUploads, UploadRideAutomatically(ride));
    }

    async Task UploadRideAutomatically(RideRecord ride)
    {
        // Let the save handler return before preparing the FIT and reporting upload progress.
        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
        StravaUploadStatus.Text = UiText.Get("Odesílám jízdu a čekám na zpracování ve Stravě…");
        StravaUploadStatus.Visibility = Visibility.Visible;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            if (await Task.Run(() => strava.TrySendAutomaticallyAsync(ride, timeout.Token)) is long id)
                StravaUploadStatus.Text = UiText.Format($"Jízda je na Stravě uložená (aktivita {id}).");
            else
                StravaUploadStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            StravaUploadStatus.Text = UiText.Get("Jízdu nelze odeslat: ") + ex.Message;
        }
    }
}
