using System.Text.Json;
using System.Text.Json.Nodes;

var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "WidgetDesk",
    "settings.json");

if (!File.Exists(path))
{
    Console.WriteLine("settings.json not found");
    return 1;
}

var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
if (root is null)
{
    Console.WriteLine("settings.json is not an object");
    return 1;
}

if (args.Length > 0) root["AiProvider"] = args[0];
if (args.Length > 1) root["AiModel"] = args[1];
if (args.Length > 2) root["AiBaseUrl"] = args[2];

File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"provider={root["AiProvider"]} model={root["AiModel"]} base='{root["AiBaseUrl"]}'");
return 0;
