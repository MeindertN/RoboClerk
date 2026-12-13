using System.Text.Json.Serialization;

namespace RoboClerk
{
    public class EliminatedRiskItem : EliminatedLinkedItem
    {

        public EliminatedRiskItem() 
        {
            //for serialization
        }

        public EliminatedRiskItem(RiskItem originalItem, string reason, EliminationReason eliminationType)
            : base(originalItem, reason, eliminationType)
        {
            // For risks, we need to keep their specific properties
            PrimaryHazard = originalItem.RiskPrimaryHazard;
            FailureMode = originalItem.RiskFailureMode;
            CauseOfFailure = originalItem.RiskCauseOfFailure;
            MethodOfDetection = originalItem.RiskMethodOfDetection;

            SeverityScore = originalItem.RiskSeverityScore;
            OccurenceScore = originalItem.RiskOccurenceScore;
            DetectabilityScore = originalItem.RiskDetectabilityScore;

            RiskControlMeasure = originalItem.RiskControlMeasure;
            RiskControlMeasureType = originalItem.RiskControlMeasureType;
            RiskControlImplementation = originalItem.RiskControlImplementation;
            ModifiedOccScore = originalItem.RiskModifiedOccScore;
            ModifiedDetScore = originalItem.RiskModifiedDetScore;
        }

        [JsonInclude]
        public string PrimaryHazard { get; private set; } = string.Empty;

        [JsonInclude]
        public string FailureMode { get; private set; } = string.Empty;

        [JsonInclude]
        public string CauseOfFailure { get; private set; } = string.Empty;

        [JsonInclude]
        public string MethodOfDetection { get; private set; } = string.Empty;

        [JsonInclude]
        public int SeverityScore { get; private set; }

        [JsonInclude]
        public int OccurenceScore { get; private set; }

        [JsonInclude]
        public int DetectabilityScore { get; private set; }

        [JsonInclude]
        public string RiskControlMeasure { get; private set; } = string.Empty;

        [JsonInclude]
        public string RiskControlMeasureType { get; private set; } = string.Empty;

        [JsonInclude]
        public string RiskControlImplementation { get; private set; } = string.Empty;

        [JsonInclude]
        public int ModifiedOccScore { get; private set; }

        [JsonInclude]
        public int ModifiedDetScore { get; private set; }
    }
}
