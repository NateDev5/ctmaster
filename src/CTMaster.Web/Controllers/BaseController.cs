using CTMaster.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authentication;
namespace CTMaster.Web.Controllers;
public abstract class BaseController:Controller { protected async Task<IActionResult> Failure(ApiException e){if(e.Status==System.Net.HttpStatusCode.Unauthorized){await HttpContext.SignOutAsync();return RedirectToAction("Login","Account");} if(e.Status==System.Net.HttpStatusCode.Forbidden)return RedirectToAction("Denied","Account");return View("Message",e.Message);} }
