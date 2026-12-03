using System.Text.Json;
using System.Xml.Linq;

namespace Ew4.Client;

public sealed partial class ClientContent
{
    // Presentation aliases only: saves, equipment, scripts and resource names keep their original IDs.
    public IReadOnlyDictionary<string, string> ItemDisplayIds { get; private set; } = new Dictionary<string, string>();

    private IReadOnlyDictionary<string, string> BuildItemDisplayIds()
    {
        var bindings = Extensions.ItemBindings.Select(b => b.Target).ToHashSet(StringComparer.Ordinal);
        string Key(XElement element)
        {
            int id = (int)element.Attribute("id")!;
            var equipment = Catalogs.Items.Items[id].Equipment;
            var setting = Extensions.EquipmentSettings?.Find(id);
            bool groupBinding = setting != null && (setting.Skills.Length > 0 || setting.UseSkill != null || setting.ReplaceLegacyEffect);
            if (bindings.Contains(equipment.Id) && !groupBinding) return equipment.Id;
            if (setting != null) return "equipment-settings/" + setting.Id;
            var attributes = new XElement("item", element.Attributes().Where(a => a.Name != "id").OrderBy(a => a.Name.ToString(), StringComparer.Ordinal)
                .Select(a => new XAttribute(a)));
            string name = (string)element.Attribute("name")!;
            return attributes.ToString(SaveOptions.DisableFormatting) + "\n" + JsonSerializer.Serialize(equipment with { Id = "" })
                + "\n" + Catalogs.Items.Items[id].Price + "\n" + EquipmentName(id, Label("name_" + name)) + "\n" + EquipmentDescription(id, Label("desc_" + name));
        }
        return ItemDefinitions.GroupBy(Key, StringComparer.Ordinal).SelectMany(group =>
        {
            var firstSetting = Extensions.EquipmentSettings?.Find((int)group.First().Attribute("id")!);
            int main = firstSetting != null && group.Any(e => (int)e.Attribute("id")! == firstSetting.Id)
                ? firstSetting.Id : group.Min(e => (int)e.Attribute("id")!);
            string canonical = "ew4.item." + main;
            return group.Select(e => new KeyValuePair<string, string>("ew4.item." + (int)e.Attribute("id")!, canonical));
        }).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }

    public string EquipmentName(int id, string fallback) => Extensions.EquipmentSettings?.Find(id)?.Name ?? fallback;
    public string EquipmentDescription(int id, string fallback) => Extensions.EquipmentSettings?.Find(id)?.Description ?? fallback;
}
