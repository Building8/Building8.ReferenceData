using System.Text.Json;
using System.Text.Json.Nodes;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.OpenDepreciation;
using SampleBranches;

namespace Building8.ReferenceData.Contract.Tests;

public class SchemaTests
{
    [Fact]
    public void SuppliedExamplesValidateIndependentlyWithFormatsEnabled()
    {
        var path = Path.GetFullPath("../../../../../schemas/examples.json", AppContext.BaseDirectory);
        var examples = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        IReferenceDataset[] adapters = [new OpenDepreciationDataset(true), new BranchDataset()];
        Assert.Equal(adapters.Length, examples.Count);
        foreach (var (item, adapter) in examples.Zip(adapters))
        {
            var schema = new Validation(adapter);
            Assert.Empty(schema.Check(Wire.Element(item)));
            item!["schemaVersion"] = 99;
            Assert.Contains(schema.Check(Wire.Element(item)), d => d.Code == "schema");
            item["schemaVersion"] = 1;
            if (item["data"]!["sourceDate"] is { } date) date["value"] = "2022-02-30";
            else item["data"]!["branchCode"] = "11";
            Assert.Contains(schema.Check(Wire.Element(item)), d => d.Code == "payload");
            item.AsObject().Remove("evidence");
            Assert.Contains(schema.Check(Wire.Element(item)), d => d.Code == "envelope");
        }
    }
}
