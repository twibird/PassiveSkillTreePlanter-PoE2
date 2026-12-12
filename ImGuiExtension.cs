using System.Collections.Generic;
using Hexa.NET.ImGui;

namespace PassiveSkillTreePlanter;

public static class ImGuiExtension
{
    public static string ComboBox(string sideLabel, string currentSelectedItem, List<string> objectList, out bool didChange,
        ImGuiComboFlags comboFlags = ImGuiComboFlags.HeightRegular)
    {
        if (ImGui.BeginCombo(sideLabel, currentSelectedItem, comboFlags))
        {
            foreach (var item in objectList)
            {
                var isSelected = currentSelectedItem == item;
                if (ImGui.Selectable(item, isSelected))
                {
                    didChange = true;
                    ImGui.EndCombo();
                    return item;
                }

                if (isSelected)
                {
                    ImGui.SetItemDefaultFocus();
                }
            }

            ImGui.EndCombo();
        }

        didChange = false;
        return currentSelectedItem;
    }
}
