using System.Text.Json.Serialization;

namespace RoboClerk
{
    public class EliminatedSOUPItem : EliminatedLinkedItem
    {
        public EliminatedSOUPItem() 
        {
            //for serialization
        }

        public EliminatedSOUPItem(SOUPItem originalItem, string reason, EliminationReason eliminationType)
            : base(originalItem, reason, eliminationType)
        {
            // For SOUPs, we need to keep their specific properties
            SOUPName = originalItem.SOUPName;
            SOUPVersion = originalItem.SOUPVersion;
            SOUPLinkedLib = originalItem.SOUPLinkedLib;
            SOUPDetailedDescription = originalItem.SOUPDetailedDescription;
            SOUPAnomalyListDescription = originalItem.SOUPAnomalyListDescription;
            SOUPEnduserTraining = originalItem.SOUPEnduserTraining;
            SOUPLicense = originalItem.SOUPLicense;
            SOUPInstalledByUser = originalItem.SOUPInstalledByUser;
            SOUPInstalledByUserText = originalItem.SOUPInstalledByUserText;
            SOUPPerformanceCritical = originalItem.SOUPPerformanceCritical;
            SOUPPerformanceCriticalText = originalItem.SOUPPerformanceCriticalText;
            SOUPCybersecurityCritical = originalItem.SOUPCybersecurityCritical;
            SOUPCybersecurityCriticalText = originalItem.SOUPCybersecurityCriticalText;
            SOUPManufacturer = originalItem.SOUPManufacturer;
        }

        [JsonInclude]
        public string SOUPName { get; private set; } = string.Empty;

        [JsonInclude]
        public string SOUPVersion { get; private set; } = string.Empty;

        [JsonInclude]
        public bool SOUPLinkedLib { get; private set; }

        [JsonInclude]
        public string SOUPDetailedDescription { get; private set; } = string.Empty;

        [JsonInclude]
        public string SOUPAnomalyListDescription { get; private set; } = string.Empty;

        [JsonInclude]
        public string SOUPEnduserTraining { get; private set; } = string.Empty;

        [JsonInclude]
        public string SOUPLicense { get; private set; } = string.Empty;

        [JsonInclude]
        public bool SOUPInstalledByUser { get; private set; }

        [JsonInclude]
        public string SOUPInstalledByUserText { get; private set; } = string.Empty;

        [JsonInclude]
        public bool SOUPPerformanceCritical { get; private set; }

        [JsonInclude]
        public string SOUPPerformanceCriticalText { get; private set; } = string.Empty;

        [JsonInclude]
        public bool SOUPCybersecurityCritical { get; private set; }

        [JsonInclude]
        public string SOUPCybersecurityCriticalText { get; private set; } = string.Empty;

        [JsonInclude]
        public string SOUPManufacturer { get; private set; } = string.Empty;
    }
}
