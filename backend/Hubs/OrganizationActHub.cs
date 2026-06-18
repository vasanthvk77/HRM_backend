using Microsoft.AspNetCore.SignalR;

namespace backend.Hubs;

public class OrganizationActHub : Hub
{
    public async Task JoinOrgGroup(int orgId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"OrgAct_{orgId}");
    }

    public async Task LeaveOrgGroup(int orgId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"OrgAct_{orgId}");
    }
}
