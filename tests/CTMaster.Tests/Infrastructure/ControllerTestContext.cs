using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CTMaster.Tests.Infrastructure;

/// <summary>
/// A ControllerContext for calling controller actions directly. It has the MVC
/// services that ControllerBase.Problem() needs, and the given user as the caller.
/// </summary>
public static class ControllerTestContext
{
    private static readonly IServiceProvider MvcServices =
        new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider();

    public static ControllerContext Create(ClaimsPrincipal? user = null) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            RequestServices = MvcServices,
            User = user ?? new ClaimsPrincipal(new ClaimsIdentity())
        }
    };
}
