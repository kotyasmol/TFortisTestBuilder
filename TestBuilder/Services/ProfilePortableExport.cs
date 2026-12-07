using System.Text.Json;
using System.Text.Json.Nodes;
using TestBuilder.Domain.Steps;

namespace TestBuilder.Services;

internal static class ProfilePortableExport
{
    public static string Create(string json, EquipmentCatalog catalog, GraphProfile? profile = null)
    {
        var root = JsonNode.Parse(ProfileCatalogLink.Attach(json, catalog, profile), new JsonNodeOptions { PropertyNameCaseInsensitive = true })!.AsObject();
        root["name"] ??= profile?.Name ?? "Новый профиль";
        GraphSerializer.RemoveRetiredNodeFields(root);
        var types = LabelTypeStore.LoadFile(AppSettings.Instance.ResolvedGraphsFolder);
        var product = ProfileCatalogLink.Resolve(catalog, root["catalogModel"]?.Deserialize<EquipmentModel>(EquipmentCatalog.JsonOptions),
            root["deviceModelId"]?.GetValue<string>() ?? profile?.DeviceModelId, root["deviceModel"]?.GetValue<string>() ?? profile?.DeviceModel);
        foreach (var node in GraphSerializer.EnumerateProfileNodes(root))
        {
            var type = GraphSerializer.UnwrapNodeType(node["type"]?.GetValue<string>() ?? node["NodeType"]?.GetValue<string>());
            if (type is not ("Print Label" or "PRINT_LABEL" or "Печать этикетки" or "Print Label (last test v1)" or
                "Print Label (layout v1)" or "Print Label (data v1)" or "Print Label (bindings v1)" or "Print Label (type v1)") ||
                GraphSerializer.PreserveUnreadableNodePayload(node) || node["useLastTestLabel"]?.GetValue<bool>() == true) continue;
            var pro = node["useQtProZplFormat"]?.GetValue<bool>() == true;
            var model = node["labelModel"];
            var id = !pro ? "SerialOnlyEpl" : model == null ? "PswUpsBox8x2Pro"
                : model.GetValueKind() == JsonValueKind.Number ? ((DeviceLabelModel)model.GetValue<int>()).ToString() : model.GetValue<string>();
            var template = node["labelTemplate"]?.Deserialize<LabelTemplateDefinition>(EquipmentCatalog.JsonOptions)
                ?? LabelTemplateCatalog.Legacy(id).CopyUpgraded();
            var typeId = node["labelTypeId"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(typeId) || types.Types.Count > 0 || types.Assignments.Count > 0)
                template = LabelTypeStore.Resolve(template, product, product?.Name, file: types, preferredTypeId: typeId);
            node["labelTemplate"] = JsonSerializer.SerializeToNode(template, EquipmentCatalog.JsonOptions);
            if (!string.IsNullOrWhiteSpace(typeId) || template.PrintAreaWidthDots != null) node["type"] = "Print Label (type v1)";
            else if (template.DataBindings != null) node["type"] = "Print Label (bindings v1)";
            else if (template.Layout != null) node["type"] = "Print Label (layout v1)";
            else if (template.SerialTextFormat != null || template.BarcodeFormat != null) node["type"] = "Print Label (data v1)";
        }
        var result = root.ToJsonString(EquipmentCatalog.JsonOptions);
        GraphSerializer.ValidateProfile(result);
        return result;
    }

}
