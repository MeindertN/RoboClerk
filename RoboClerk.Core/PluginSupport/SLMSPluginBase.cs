using System;
using System.Collections.Generic;
using Tomlyn.Model;
using RoboClerk.Core.Configuration;

namespace RoboClerk
{
    public abstract class SLMSPluginBase : DataSourcePluginBase
    {
        private readonly Dictionary<string, TruthItemConfig> truthItemConfig = new();
        protected IReadOnlyDictionary<string, TruthItemConfig> Trackers => truthItemConfig;
        protected TruthItemConfig PrsConfig => truthItemConfig["SystemRequirement"];
        protected TruthItemConfig SrsConfig => truthItemConfig["SoftwareRequirement"];
        protected TruthItemConfig DocConfig => truthItemConfig["DocumentationRequirement"];
        protected TruthItemConfig CntConfig => truthItemConfig["DocContent"];
        protected TruthItemConfig TcConfig => truthItemConfig["SoftwareSystemTest"];
        protected TruthItemConfig BugConfig => truthItemConfig["Anomaly"];
        protected TruthItemConfig RiskConfig => truthItemConfig["Risk"];
        protected TruthItemConfig SoupConfig => truthItemConfig["SOUP"];

        protected TomlArray ignoreList = new TomlArray();

        private readonly Dictionary<string, HashSet<string>> inclusionFilters = new();
        private readonly Dictionary<string, HashSet<string>> exclusionFilters = new();

        protected SLMSPluginBase(IFileProviderPlugin fileSystem) : base(fileSystem) { }

        public override void InitializePlugin(IConfiguration configuration)
        {
            try
            {
                var config = GetConfigurationTable(configuration.PluginConfigDir, $"{name}.toml");
                AddTruthItemConfig("SystemRequirement", config);
                AddTruthItemConfig("SoftwareRequirement", config);
                AddTruthItemConfig("DocumentationRequirement", config);
                AddTruthItemConfig("SoftwareSystemTest", config);
                AddTruthItemConfig("Anomaly", config);
                AddTruthItemConfig("Risk", config);
                AddTruthItemConfig("SOUP", config);
                AddTruthItemConfig("DocContent", config);

                if (!config.TryGetValue("Ignore", out var ignored))
                {
                    logger.Warn($"Key \"Ignore\" missing from configuration file for {name}. Attempting to continue.");
                }
                ignoreList = (TomlArray)ignored ?? new TomlArray();
                ReadFilters(config, "ExcludedItemFilter", exclusionFilters);
                ReadFilters(config, "IncludedItemFilter", inclusionFilters);
                ConfigureSource(configuration, config);
            }
            catch (FormatException e)
            {
                logger.Error(e, $"Invalid configuration for {name}. {e.Message}");
                throw;
            }
            catch (Exception e)
            {
                logger.Error(e, $"Error reading configuration file for {name}.");
                throw new Exception($"The {name} could not read its configuration. Aborting...", e);
            }
        }

        // Plugins can read their own settings from the same parsed TOML as the trackers and filters.
        protected virtual void ConfigureSource(IConfiguration configuration, TomlTable config) { }

        private void ReadFilters(TomlTable config, string key, Dictionary<string, HashSet<string>> filters)
        {
            filters.Clear();
            if (config.TryGetValue(key, out var table))
            {
                foreach (var (field, values) in (TomlTable)table)
                {
                    filters[field] = GetFilterValues((TomlArray)values, key);
                }
            }
        }

        private HashSet<string> GetFilterValues(TomlArray values, string id)
        {
            HashSet<string> vs = new HashSet<string>();
            foreach (var value in values)
            {
                if (value is string str)
                {
                    vs.Add(str);
                }
                else
                {
                    logger.Error($"One or more values in the {id} list in the {name} configuration file is not a string. Cannot parse.");
                    throw new Exception($"{id} list value not a string.");
                }
            }
            return vs;
        }

        private void AddTruthItemConfig(string itemName, TomlTable config)
        {
            if (config.ContainsKey(itemName))
            {
                try
                {
                    TomlTable item = (TomlTable)config[itemName];
                    string nm = GetObjectForKey<string>(item, "name", true);
                    bool flt = GetObjectForKey<bool>(item, "filter", true);
                    truthItemConfig[itemName] = new TruthItemConfig(nm, flt);
                }
                catch 
                {
                    logger.Error($"{name} configuration file has an entry for {itemName} but it is not valid.");
                    throw;
                }
            }
            else
            {
                throw new ArgumentException($"{name} configuration file does not contain valid truth item configuration for \"{itemName}\".");
            }
        }

        protected bool HasFilters => inclusionFilters.Count != 0 || exclusionFilters.Count != 0;

        protected bool ExcludeItem(string fieldName, HashSet<string> values)
            => exclusionFilters.TryGetValue(fieldName, out var filter) && filter.Overlaps(values);

        protected bool IncludeItem(string fieldName, HashSet<string> values)
            => !inclusionFilters.TryGetValue(fieldName, out var filter) || filter.Overlaps(values);

        protected void TrimLinkedItems<T>(List<T> items, List<string> retrievedIDs)
        {
            foreach (var item in items)
            {
                LinkedItem linkedItem = item as LinkedItem;
                List<ItemLink> linkedItemsToRemove = new List<ItemLink>();
                foreach (var itemLink in linkedItem.LinkedItems)
                {
                    // unit tests are a special case, we cannot use this function to remove those links because
                    // the unit tests do not come from the SLMS. Otherwise this function would remove all software
                    // system tests that are "kicked" to the unit level test plan.
                    if (!retrievedIDs.Contains(itemLink.TargetID) && itemLink.LinkType != ItemLinkType.UnitTest)
                    {
                        logger.Warn($"Removing a {itemLink.LinkType} link from item \"{linkedItem.ItemID}\" to item with ID \"{itemLink.TargetID}\" because that item has a status that causes it to be ignored.");
                        linkedItemsToRemove.Add(itemLink);
                    }
                }
                foreach (var itemLink in linkedItemsToRemove)
                {
                    linkedItem.RemoveLinkedItem(itemLink); //remove the link to an ignored item
                }
            }
        }
    }
}
