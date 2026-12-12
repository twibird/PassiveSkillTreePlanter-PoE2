using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace PassiveSkillTreePlanter;

public class TreeConfig
{
    public class Tree
    {
        private ESkillTreeType? _type;
        public string SkillTreeUrl = "";
        public string Tag = "";

        [JsonIgnore]
        public ESkillTreeType Type
        {
            get
            {
                if (_type is { } type)
                {
                    return type;
                }

                var (nodes, decodedType) = TreeEncoder.DecodeUrl(SkillTreeUrl);
                _type = nodes != null ? decodedType : ESkillTreeType.Unknown;
                return _type.Value;
            }
        }

        public void ResetType()
        {
            _type = null;
        }
    }

    public class SkillTreeData
    {
        public string Notes { get; set; } = "";
        public List<Tree> Trees { get; set; } = new List<Tree>();
        public string BuildLink { get; set; } = "";
        internal bool Modified { get; set; }
    }

    public static List<string> GetBuilds(string buildDirectory)
    {
        return new DirectoryInfo(buildDirectory).GetFiles("*.json")
            .Select(x => Path.GetFileNameWithoutExtension(x.Name))
            .ToList();
    }

    public static SkillTreeData LoadBuild(string buildDirectory, string buildName)
    {
        return LoadSettingFile<SkillTreeData>(Path.Join(buildDirectory, buildName + ".json"));
    }

    public static TSettingType LoadSettingFile<TSettingType>(string fileName)
    {
        if (!File.Exists(fileName))
        {
            return default;
        }

        return JsonConvert.DeserializeObject<TSettingType>(File.ReadAllText(fileName));
    }

    public static void SaveSettingFile<TSettingType>(string fileName, TSettingType setting)
    {
        var path = fileName + ".json";
        var contents = JsonConvert.SerializeObject(setting, Formatting.Indented);
        File.WriteAllText(path, contents);
    }
}
