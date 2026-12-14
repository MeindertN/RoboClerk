using Microsoft.CodeAnalysis.Scripting;
using RoboClerk.Core.Configuration;
using RoboClerk.Core;
using System;
using System.Collections.Generic;
using System.Text;

namespace RoboClerk.ContentCreators
{
    abstract public class RequirementBase : MultiItemContentCreator
    {
        protected List<RequirementItem> requirements = new List<RequirementItem>();
        protected string requirementName = string.Empty;
        protected TraceEntity sourceType = null;

        /// <summary>
        /// Gets the requirement type name for this specific requirement class (e.g., "System", "Software", "Documentation")
        /// </summary>
        protected abstract string RequirementTypeName { get; }

        public RequirementBase(IDataSources data, ITraceabilityAnalysis analysis, IConfiguration config)
            : base(data, analysis, config)
        {
        }

        /// <summary>
        /// Creates static metadata for a requirement content creator.
        /// Includes both common multi-item parameters and requirement-specific parameters.
        /// </summary>
        protected static ContentCreatorMetadata CreateRequirementMetadata(string requirementType)
        {
            // Create the list of all parameters (common + specific)
            var parameters = new List<ContentCreatorParameter>();
            
            // Add common multi-item parameters from base class
            parameters.AddRange(GetCommonMultiItemParametersStatic(typeof(RequirementItem)));
            
            // Add requirement-specific parameters
            parameters.Add(new ContentCreatorParameter("RequirementState", 
                "Filter requirements by state", 
                ParameterValueType.String, required: false)
            {
                ExampleValue = "Approved"
            });
            parameters.Add(new ContentCreatorParameter("RequirementAssignee", 
                "Filter requirements by assignee", 
                ParameterValueType.String, required: false)
            {
                ExampleValue = "John.Doe"
            });
            
            var metadata = new ContentCreatorMetadata("SLMS", $"{requirementType} Requirement", 
                $"Manages and displays {requirementType.ToLower()} requirements")
            {
                Category = "Requirements & Traceability",
                Tags = new List<ContentCreatorTag>
                {
                    new ContentCreatorTag($"{requirementType}Requirement", $"Displays detailed {requirementType.ToLower()} requirement information", $"{requirementType}Requirement")
                    {
                        Category = "Requirement Management",
                        Description = $"Displays {requirementType.ToLower()} requirements with all details including description, status, and traceability.",
                        Parameters = parameters,
                        ExampleUsage = $"@@SLMS:{requirementType}Requirement()@@"
                    }
                }
            };
            return metadata;
        }

        /// <summary>
        /// Override GetMetadata to prevent base class from adding common parameters twice.
        /// Since CreateRequirementMetadata already includes all parameters, we return it directly.
        /// </summary>
        public override ContentCreatorMetadata GetMetadata()
        {
            // Return the metadata directly without calling base.GetMetadata()
            // because CreateRequirementMetadata already includes common parameters
            return GetContentCreatorMetadata();
        }

        protected override ContentCreatorMetadata GetContentCreatorMetadata()
        {
            // Use the requirement type name from the derived class
            return CreateRequirementMetadata(RequirementTypeName);
        }

        protected override string GenerateContent(IRoboClerkTag tag, List<LinkedItem> items, TraceEntity te, TraceEntity docTE)
        {
            StringBuilder output = new StringBuilder();
            var dataShare = CreateScriptingBridge(tag, te);
            var renderer = GetItemTemplate("Requirement");
            
            int count = items.Count;
            int index = 0;
            foreach (var item in items)
            {
                RequirementItem? reqItem = item as RequirementItem;
                if (reqItem == null)
                {
                    throw new Exception("Item passed into requirement content creator is not a RequirementItem.");
                }
                dataShare.Item = reqItem;
                var scriptItem = (RequirementItem)dataShare.Item;
                string oldDescription = scriptItem.RequirementDescription;
                try
                {
                    scriptItem.RequirementDescription = TagFieldWithAIComment(reqItem.ItemID, oldDescription);
                    dataShare.Index = index;
                    dataShare.Count = count;
                    dataShare.IsFirst = index == 0;
                    dataShare.IsLast = index == count - 1;
                    string result = renderer.RenderItemTemplate(dataShare);
                    AddAITagsToContent(output, result, te.ID, reqItem.ItemID);
                }
                finally
                {
                    scriptItem.RequirementDescription = oldDescription;
                }
                index++;
            }
            
            ProcessTraces(docTE, dataShare);
            return output.ToString();
        }
    }
}
