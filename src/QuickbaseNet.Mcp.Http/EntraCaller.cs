using System.Security.Claims;

namespace QuickbaseNet.Mcp.Http;

/// <summary>The Entra user or app behind the current request, identified by object ID.</summary>
internal sealed class EntraCaller(IHttpContextAccessor http) : ICaller
{
    public string Id
    {
        get
        {
            var user = http.HttpContext?.User;
            return user?.FindFirstValue("oid") ?? user?.FindFirstValue("sub") ?? "anonymous";
        }
    }
}
