using Tomlyn.Model;

namespace RoboClerk.Core.Configuration
{
    public class ConfigurationValues
    {
        private volatile Dictionary<string, string> keyValues = new();

        public Dictionary<string, string> ToDictionary() => new(keyValues);

        // Publish the complete set at once so readers never see a partially replaced table.
        public void ReplaceAll(IReadOnlyDictionary<string, string> values) => keyValues = new(values);

        public void FromToml(TomlTable toml)
        {
            if (!toml.ContainsKey("ConfigValues"))
            {
                throw new Exception("Required configuration element \"ConfigValues\" is missing from project configuration file. Cannot continue.");
            }
            foreach (var val in (TomlTable)toml["ConfigValues"])
            {
                keyValues[val.Key] = (string)val.Value;
            }
        }

        public bool HasKey(string key)
        {
            return keyValues.ContainsKey(key);
        }

        public string GetValue(string key)
        {
            return keyValues.TryGetValue(key, out var value) ? value : "NOT FOUND";
        }

        public void SetValue(string key, string value)
        {
            keyValues[key] = value;
        }

        public void Clear()
        {
            keyValues.Clear();
        }

        public IEnumerable<string> Keys => keyValues.Keys;
    }
}
