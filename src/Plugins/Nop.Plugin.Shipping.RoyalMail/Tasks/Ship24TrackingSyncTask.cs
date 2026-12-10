using Nop.Plugin.Shipping.RoyalMail.Services;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Shipping.RoyalMail.Tasks;

/// <summary>
/// Backup scheduled task that polls active Ship24 trackers and retries transient registration failures
/// </summary>
public class Ship24TrackingSyncTask : IScheduleTask
{
    private readonly IShip24TrackingService _ship24TrackingService;

    public Ship24TrackingSyncTask(IShip24TrackingService ship24TrackingService)
    {
        _ship24TrackingService = ship24TrackingService;
    }

    public async Task ExecuteAsync()
    {
        await _ship24TrackingService.SyncPendingTrackingsAsync(forcePoll: false);
    }
}
