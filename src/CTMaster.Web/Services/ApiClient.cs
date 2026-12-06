using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
namespace CTMaster.Web.Services;
public class BearerHandler(IHttpContextAccessor context) : DelegatingHandler { protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { var token = context.HttpContext is { } ctx ? await ctx.GetTokenAsync("access_token") : null; if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token); return await base.SendAsync(request,ct); } }
public class ApiException(HttpStatusCode status, string message) : Exception(message) { public HttpStatusCode Status {get;} = status; }
public class ApiClient(HttpClient http) {
 static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
 public async Task<T> Get<T>(string path) where T : class { using var r = await Send(HttpMethod.Get,path); return await r.Content.ReadFromJsonAsync<T>(Json) ?? throw new ApiException(r.StatusCode,"Empty API response."); }
 public async Task<T> Post<T>(string path, object body) where T : class { using var r = await Send(HttpMethod.Post,path,body); return await r.Content.ReadFromJsonAsync<T>(Json) ?? throw new ApiException(r.StatusCode,"Empty API response."); }
 public async Task Write(HttpMethod method,string path,object? body=null) { using var r = await Send(method,path,body); }
 async Task<HttpResponseMessage> Send(HttpMethod method,string path,object? body=null) { using var req = new HttpRequestMessage(method,path); if(body!=null) req.Content=JsonContent.Create(body,options:Json); HttpResponseMessage r; try { r=await http.SendAsync(req); } catch(HttpRequestException) { throw new ApiException(HttpStatusCode.ServiceUnavailable,"The API is unavailable. Please try again later."); } if(r.IsSuccessStatusCode) return r; using(r) { var message=await r.Content.ReadAsStringAsync(); try { using var doc=JsonDocument.Parse(message); var root=doc.RootElement; if(root.TryGetProperty("errors",out var errors)) message=string.Join(" ",errors.EnumerateObject().SelectMany(e=>e.Value.EnumerateArray()).Select(e=>e.GetString())); else if(root.TryGetProperty("detail",out var detail)) message=detail.GetString()??message; else if(root.TryGetProperty("message",out var msg)) message=msg.GetString()??message; else if(root.TryGetProperty("title",out var title)) message=title.GetString()??message; } catch(JsonException) {} if((int)r.StatusCode>=500 || string.IsNullOrWhiteSpace(message)) message="API request failed ("+(int)r.StatusCode+")."; throw new ApiException(r.StatusCode,message); } }
}
