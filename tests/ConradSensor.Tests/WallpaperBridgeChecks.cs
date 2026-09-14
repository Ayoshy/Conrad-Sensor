using System.Net;
using System.Net.Http.Json;
using ConradSensor;

internal static class WallpaperBridgeChecks
{
    public static async Task Run(Action<string, bool> check)
    {
        var commands = new List<WallpaperCommand>();
        await using var bridge = new WallpaperBridge("test-pairing-token",
            () => Task.FromResult(GpuControlState.Unavailable("Test: no hardware")),
            request =>
            {
                if (request.Action == "apply") throw new InvalidOperationException("Test UAC cancellation");
                commands.Add(request);
                return Task.CompletedTask;
            }, port: 0);
        await bridge.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(bridge.Address) };
        check("bridge rejects unpaired state reads", (await client.GetAsync("/state")).StatusCode == HttpStatusCode.Unauthorized);
        check("bridge rejects unpaired GPU commands", (await client.PostAsJsonAsync("/command", new { action = "heatwave", enabled = true })).StatusCode == HttpStatusCode.Unauthorized);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/command");
        preflight.Headers.Add("Origin", "null");
        check("file wallpaper preflight", (await client.SendAsync(preflight)).StatusCode == HttpStatusCode.NoContent);
        client.DefaultRequestHeaders.Add("X-Conrad-Token", "test-pairing-token");
        var state = await client.GetFromJsonAsync<WallpaperState>("/state");
        check("bridge starts with unavailable sensors", state?.Snapshot is null && state?.Busy == false);
        check("bridge exposes GPU capabilities", (await client.GetFromJsonAsync<GpuControlState>("/gpu"))?.Available == false);
        check("bridge rejects unknown commands", (await client.PostAsJsonAsync("/command", new { action = "shell" })).StatusCode == HttpStatusCode.BadRequest);
        check("bridge rejects incomplete commands", (await client.PostAsJsonAsync("/command", new { action = "heatwave" })).StatusCode == HttpStatusCode.BadRequest);
        var response = await client.PostAsJsonAsync("/command", new { action = "heatwave", enabled = false });
        check("bridge forwards explicit heatwave state", response.IsSuccessStatusCode && commands.Count == 1 && commands[0].Enabled == false);
        var failure = await client.PostAsJsonAsync("/command", new { action = "apply", settings = new { fanManual = true, fanPercent = 60, thermalLimitCelsius = 75 } });
        check("bridge reports rejected GPU changes", failure.StatusCode == HttpStatusCode.Conflict && (await failure.Content.ReadAsStringAsync()).Contains("Test UAC cancellation"));
        check("bridge does not cache sensor data", response.Headers.CacheControl?.NoStore == true);
    }
}
