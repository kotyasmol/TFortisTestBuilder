using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TestBuilder.Services;

/// <summary>In-memory preparation belongs to a profile version, never to a production result.</summary>
internal static class FirstRunProfileKey
{
    public static string Create(string? path, string json)
    {
        var graph = JsonNode.Parse(json)!.AsObject();
        graph.Remove("updatedAt");
        graph.Remove("board");
        graph.Remove("registerIndicators");
        graph.Remove("pingMonitor");
        graph.Remove("reportTemplate");
        StripLayout(graph);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(graph.ToJsonString())));
        return (path == null ? "unsaved" : Path.GetFullPath(path)) + ":" + digest;
    }

    private static void StripLayout(JsonObject graph)
    {
        if (graph["nodes"] is not JsonArray nodes) return;
        foreach (var item in nodes)
        {
            if (item is not JsonObject node) continue;
            if (node["type"]?.GetValue<string>() is "Start (parallel v1)" or "Start (board v1)" or "Start (connections v1)" or "Start (actions v1)" or "Start (indicators v1)" or "Start (ping v1)" or "Start (action state v1)" or "Start (action labels v1)" or GraphSerializer.ReportStartType or GraphSerializer.CatalogSerialsStartType or GraphSerializer.FilteredReportStartType)
                node["type"] = "Start";
            node.Remove("x"); node.Remove("y"); node.Remove("color"); node.Remove("boardElements");
            node.Remove("useCustomColor");
            node.Remove("loopFields");
            node.Remove("excludedReportEntries");
            node.Remove("singleDevice");
            node.Remove("customName");
            node.Remove("operatorName");
            if (node["body"] is JsonObject body) StripLayout(body);
            if (node["bodyGraph"] is JsonObject bodyGraph) StripLayout(bodyGraph);
        }
        if (graph["quickActions"] is JsonArray actions)
            foreach (var action in actions.OfType<JsonObject>())
            {
                if (action["graph"] is JsonObject on) StripLayout(on);
                if (action["offGraph"] is JsonObject off) StripLayout(off);
            }
    }
}
