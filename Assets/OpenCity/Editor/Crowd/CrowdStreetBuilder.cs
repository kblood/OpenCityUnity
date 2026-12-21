using System.IO;
using OpenCity.CityData;
using OpenCity.Crowd;
using OpenCity.CrowdData;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Crowd
{
    /// <summary>
    /// Bakes the crowd's street for a player build (U7b): Generated/Resources/CrowdGraph.bytes (the export's graph.json) and
    /// CrowdStreet.bytes (CrowdCity.StreetJson: carriageways, pavement, districts, the solids by the walk lines). The game reads
    /// them with CrowdCity.FromTexts, the same path the dotnet soak takes from the export. Rebuilt when the export or CrowdCity.StreetVersion changes.
    /// </summary>
    public static class CrowdStreetBuilder
    {
        public const string Dir = CityImport.CityImporter.ResourcesDir;
        public const string GraphPath = Dir + "/" + CrowdDirector.GraphResource + ".bytes";
        public const string StreetPath = Dir + "/" + CrowdDirector.StreetResource + ".bytes";

        public static string Ensure()
        {
            var export = CityExport.Open(CityImport.CityImporter.ExportDir, verify: false);
            string sha = export.Lock.ExportSha256;
            if (File.Exists(GraphPath) && File.Exists(StreetPath) && File.ReadAllText(StreetPath).Contains(CrowdCity.StreetStamp(export)))
                return $"crowd street up to date ({sha.Substring(0, 12)})";
            Directory.CreateDirectory(Dir);
            string graph = File.ReadAllText(Path.Combine(CityImport.CityImporter.ExportDir, "graph.json"));
            string street = CrowdCity.StreetJson(export, graph);
            File.WriteAllText(GraphPath, graph);
            File.WriteAllText(StreetPath, street);
            AssetDatabase.ImportAsset(GraphPath);
            AssetDatabase.ImportAsset(StreetPath);
            var city = CrowdCity.FromTexts(graph, street);
            string summary = $"crowd street baked: {city.Graph.Nodes.Count} walk nodes, {city.Graph.Edges.Count} edges, {city.Solids.Count} solids, " +
                $"{city.Signals.Signalled.Count} signals ({street.Length / 1024} KB)";
            Debug.Log("[crowd] " + summary);
            return summary;
        }
    }
}
