using WidgetDesk.Services;

Console.WriteLine("Output devices:");
foreach (var d in AudioService.GetDevices(AudioDataFlow.Render))
{
    Console.WriteLine($"  {(d.IsDefault ? "*" : " ")} {d.Name}  [{d.Id}]");
}

Console.WriteLine("\nInput devices:");
foreach (var d in AudioService.GetDevices(AudioDataFlow.Capture))
{
    Console.WriteLine($"  {(d.IsDefault ? "*" : " ")} {d.Name}");
}

var volume = AudioService.GetMasterVolume();
var muted = AudioService.GetMute();
Console.WriteLine($"\nMaster volume: {volume:P0}  muted={muted}");

// Round-trip the master volume to prove the endpoint is live.
AudioService.SetMasterVolume(0.42f);
var readBack = AudioService.GetMasterVolume();
Console.WriteLine($"Set 0.42 -> {readBack:0.00}  ({(Math.Abs(readBack - 0.42f) < 0.02f ? "OK" : "MISMATCH")})");
AudioService.SetMasterVolume(volume);

// Re-assert the current default device: validates IPolicyConfig without changing anything.
var current = AudioService.GetDevices(AudioDataFlow.Render).FirstOrDefault(d => d.IsDefault);
if (current is not null)
{
    var ok = AudioService.SetDefaultDevice(current.Id, AudioDataFlow.Render);
    Console.WriteLine($"\nRe-set current default output: {ok}");
}

var currentIn = AudioService.GetDevices(AudioDataFlow.Capture).FirstOrDefault(d => d.IsDefault);
if (currentIn is not null)
{
    var ok = AudioService.SetDefaultDevice(currentIn.Id, AudioDataFlow.Capture);
    Console.WriteLine($"Re-set current default input:  {ok}");
}

Console.WriteLine("\nSessions:");
foreach (var s in AudioService.GetSessions())
{
    Console.WriteLine($"  {s.ProcessName,-24} {s.Volume:P0} {(s.Muted ? "(muted)" : "")}");
}

return 0;
