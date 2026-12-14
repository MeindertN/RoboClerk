using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RoboClerk
{
    public class EliminatedSoftwareSystemTestItem : EliminatedLinkedItem
    {
        public EliminatedSoftwareSystemTestItem() 
        {
            //for serialization
        }
        
        public EliminatedSoftwareSystemTestItem(SoftwareSystemTestItem originalItem, string reason, EliminationReason eliminationType)
            : base(originalItem, reason, eliminationType)
        {
            // For software system test items, we need to keep their specific properties

            TestCaseState = originalItem.TestCaseState;
            TestCaseDescription = originalItem.TestCaseDescription;
            TestCaseAutomated = originalItem.TestCaseAutomated;
            TestCaseToUnitTest = originalItem.TestCaseToUnitTest;
            TestCaseSteps = originalItem.TestCaseSteps.ToList();
        }

        [JsonInclude]
        public string TestCaseState { get; private set; } = string.Empty;

        [JsonInclude]
        public string TestCaseDescription { get; private set; } = string.Empty;

        [JsonInclude]
        public bool TestCaseAutomated { get; private set; }

        [JsonInclude]
        public bool TestCaseToUnitTest { get; private set; }

        [JsonInclude]
        public List<TestStep> TestCaseSteps { get; private set; } = new();

        internal override LinkedItem CopyForCalculation()
        {
            var copy = (EliminatedSoftwareSystemTestItem)base.CopyForCalculation();
            copy.TestCaseSteps = TestCaseSteps.Select(step => new TestStep(step.Step, step.Action, step.ExpectedResult)).ToList();
            return copy;
        }
    }
}
