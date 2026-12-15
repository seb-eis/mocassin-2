// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Core.Tests.TestSupport;

namespace Mocassin.Core.Tests.Project;

[Trait("Tier", "PR-fast")]
public sealed class ProjectJsonTests
{
    [Fact]
    public void ModelSiteEnergiesIsRejectedAsUnknownProperty()
    {
        var project = EnergyTestModels.CreateProject(new ModelDefinition());
        var root = JsonNode.Parse(ProjectJson.Serialize(project))!.AsObject();
        root["model"]!["siteEnergies"] = new JsonArray();

        Assert.Throws<JsonException>(() => ProjectJson.Deserialize(root.ToJsonString()));
    }
}
