using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RoboClerk
{
    public class SoftwareSystemTestItem : LinkedItem
    {
        private string testCaseState = string.Empty;
        private string testCaseDescription = string.Empty;
        private bool testCaseAutomated = false;
        private bool testCaseToUnitTest = false;
        private List<TestStep> testCaseSteps = new List<TestStep>();

        internal override LinkedItem CopyForCalculation()
        {
            var copy = (SoftwareSystemTestItem)base.CopyForCalculation();
            copy.testCaseSteps = testCaseSteps.Select(step => new TestStep(step.Step, step.Action, step.ExpectedResult)).ToList();
            return copy;
        }

        public SoftwareSystemTestItem()
        {
            type = "SoftwareSystemTest";
            id = Guid.NewGuid().ToString();
        }

        public string TestCaseState
        {
            get => testCaseState;
            set => testCaseState = value;
        }

        public string TestCaseDescription
        {
            get => testCaseDescription;
            set => testCaseDescription = value;
        }

        [JsonInclude]
        public IEnumerable<TestStep> TestCaseSteps
        {
            get => testCaseSteps;
            private set => testCaseSteps = value?.ToList() ?? [];
        }

        public bool TestCaseAutomated
        {
            get => testCaseAutomated;
            set => testCaseAutomated = value;
        }

        public bool TestCaseToUnitTest
        {
            get => testCaseToUnitTest;
            set => testCaseToUnitTest = value;
        }

        public void AddTestCaseStep(TestStep step)
        {
            testCaseSteps.Add(step);
        }

        public void ClearTestCaseSteps()
        {
            testCaseSteps.Clear();
        }

        public void KickToUnitTest(string id)
        {
            if (id != null && id.Length > 0)
            {
                testCaseToUnitTest = true;
                linkedItems.Add(new ItemLink(id, ItemLinkType.UnitTest));
            }
        }

        static public List<TestStep> GetTestSteps(string testDescription)
        {
            string[] lines = testDescription.Split('\n');
            List<TestStep> output = new List<TestStep>();
            bool thenFound = false;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue; //skip empty lines
                }
                if (!line.Contains("THEN:", StringComparison.OrdinalIgnoreCase) && !thenFound)
                {
                    output.Add(new TestStep((output.Count + 1).ToString(), line, string.Empty));
                }
                else
                {
                    if (!thenFound)
                    {
                        if (output.Count == 0)
                        {
                            throw new FormatException("A test action is required before the first THEN line.");
                        }
                        thenFound = true;
                        output[^1].ExpectedResult = line;
                    }
                    else if (line.Contains("WHEN:", StringComparison.OrdinalIgnoreCase))
                    {
                        output.Add(new TestStep((output.Count + 1).ToString(), line, string.Empty));
                        thenFound = false;
                    }
                    else if (!line.Contains("AND:", StringComparison.OrdinalIgnoreCase))
                    {
                        output[^1].ExpectedResult += '\n' + line;
                    }
                    else
                    {
                        output.Add(new TestStep((output.Count + 1).ToString(), string.Empty, line));
                    }
                }
            }
            return output;
        }
    }
}

