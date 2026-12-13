namespace RoboClerk.Core.Configuration
{
    public static class ConfigurationOverrides
    {
        public static Dictionary<string, string> Parse(IEnumerable<string> options)
        {
            var overrides = new Dictionary<string, string>();
            int position = 0;
            foreach (var option in options)
            {
                position++;
                if (option == ",")
                    continue;

                var parts = option.Split('=', 2);
                if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]))
                {
                    // A malformed token may itself be a secret.
                    throw new ArgumentException($"Invalid override at position {position}. Expected <IDENTIFIER>=<VALUE>.");
                }

                overrides[parts[0]] = parts[1];
            }
            return overrides;
        }
    }
}
