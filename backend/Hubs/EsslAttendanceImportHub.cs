using Microsoft.AspNetCore.SignalR;

namespace backend.Hubs
{
    public class EsslAttendanceImportHub : Hub
    {
        public async Task JoinImportGroup(string organizationId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"EsslImport_{organizationId}");
        }

        public async Task LeaveImportGroup(string organizationId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"EsslImport_{organizationId}");
        }
    }
}
