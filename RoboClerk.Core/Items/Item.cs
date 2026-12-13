using System;
using System.Text.Json.Serialization;

namespace RoboClerk
{
    public abstract class Item
    {
        protected string id = string.Empty;
        protected string title = string.Empty;
        //Note that the type must match the name of the truth item as defined in the projectConfig.
        //E.g. the type of the software requirement item is "SoftwareRequirement"
        protected string type = string.Empty;
        protected string category = string.Empty;
        protected string revision = string.Empty;
        protected string targetVersion = string.Empty;
        protected string status = string.Empty;
        protected string project = string.Empty;
        protected DateTime lastUpdated = DateTime.MinValue;
        protected Uri? link;

        public string ItemID
        {
            get => id;
            set => id = value;
        }

        public string ItemTitle
        {
            get => title;
            set => title = value;
        }

        public string ItemCategory
        {
            get => category;
            set => category = value;
        }

        [JsonInclude]
        public string ItemType
        {
            get => type;
            private init
            {
                // Eliminated items need the original type. Active items set it in their constructor.
                if (string.IsNullOrEmpty(type))
                {
                    type = value;
                }
            }
        }

        public string ItemProject
        {
            get => project;
            set => project = value;
        }

        public string ItemRevision
        {
            set => revision = value;
            get => revision;
        }

        public string ItemStatus
        {
            set => status = value;
            get => status;
        }

        public string ItemTargetVersion
        {
            set => targetVersion = value;
            get => targetVersion;
        }

        public DateTime ItemLastUpdated
        {
            get => lastUpdated;
            set => lastUpdated = value;
        }

        public bool HasLink
        {
            get => link != null;
        }

        public Uri Link
        {
            get => link;
            set => link = value;
        }
    }
}