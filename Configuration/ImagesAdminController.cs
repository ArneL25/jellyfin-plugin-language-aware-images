using System.Text.Json;
using Jellyfin.Plugin.LanguageAwareImages.Providers;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.LanguageAwareImages.Configuration;

[ApiController]
[Route("LanguageAwareImages/Manage")]
[Authorize(Policy = Policies.RequiresElevation)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ImagesAdminController : ControllerBase
{
    // Use fixed property names independently of Jellyfin's optional casing profiles.
    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 4 };
    private static JsonResult Json(object value) => new(value, Options);

    [HttpGet]
    public IActionResult Read() => Json(Plugin.Instance!.AdminView());

    [HttpPost("Test")]
    [Consumes("application/json")]
    [RequestSizeLimit(256)]
    public async Task<IActionResult> Test(CancellationToken token)
    {
        if (Request.Headers["X-LAI-Admin"] != "1") return BadRequest();
        var plugin = Plugin.Instance!;
        string result = await ApiActivity.Shared.TestAsync(TmdbRequests.Shared,
            () => plugin.Configuration.Credential, token).ConfigureAwait(false);
        return Json(new { Result = result, Status = ApiActivity.Shared.Read(plugin.Configuration.Credential) });
    }

    [HttpPost("Save")]
    [Consumes("application/json")]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Save(CancellationToken token)
    {
        if (Request.Headers["X-LAI-Admin"] != "1") return BadRequest();
        SettingsUpdate? update;
        try
        {
            update = await JsonSerializer.DeserializeAsync<SettingsUpdate>(Request.Body,
                Options, token).ConfigureAwait(false);
        }
        catch (JsonException) { return BadRequest(); }

        if (update == null) return BadRequest();
        var plugin = Plugin.Instance!;
        var error = plugin.Apply(update);
        return error == null ? Json(plugin.AdminView()) : Json(new { Error = error });
    }
}
