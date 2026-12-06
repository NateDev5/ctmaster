using System.Security.Claims;
using System.Text.Json;
using CTMaster.Web.Models;
using CTMaster.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
namespace CTMaster.Web.Controllers;
public class AccountController(ApiClient api):Controller {
 [HttpGet] public IActionResult Login()=>View(new LoginForm());
 [HttpPost] public async Task<IActionResult> Login(LoginForm model) { if(!ModelState.IsValid)return View(model); try { var reply=await api.Post<TokenReply>(Routes.Token,model); var token=reply.AccessToken??throw new InvalidOperationException(); if(reply.ExpiresAt<=DateTimeOffset.UtcNow) throw new InvalidOperationException(); var claims=new List<Claim>{new(ClaimTypes.Name,reply.FullName),new(ClaimTypes.NameIdentifier,reply.UserId),new(ClaimTypes.Email,model.Email)}; claims.AddRange(reply.Roles.Select(role=>new Claim(ClaimTypes.Role,role))); var props=new AuthenticationProperties{ExpiresUtc=reply.ExpiresAt}; props.StoreTokens(new[]{new AuthenticationToken{Name="access_token",Value=token}}); await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,new ClaimsPrincipal(new ClaimsIdentity(claims,CookieAuthenticationDefaults.AuthenticationScheme)),props); return RedirectToAction("Index","Venues"); } catch(ApiException e){ModelState.AddModelError("",e.Message);} catch(Exception e) when(e is FormatException or JsonException or InvalidOperationException or IndexOutOfRangeException){ModelState.AddModelError("","The API returned an invalid login token.");} return View(model); }
 [HttpPost] public async Task<IActionResult> Logout(){await HttpContext.SignOutAsync();return RedirectToAction(nameof(Login));}
 public IActionResult Denied()=>View("Message","You do not have permission to access this page."); public IActionResult Error()=>View("Message","Something went wrong. Please try again."); }
