using System.Text.RegularExpressions;

namespace ExpenseTracker.API.Services;

public static class CopilotResponseSanitizer
{
    public static string Sanitize(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return string.Empty;
        }

        var sanitized = reply;

        // Replace phrases like "use the 'get_categories' command" or "call the search_knowledge tool".
        sanitized = Regex.Replace(
            sanitized,
            @"\b(?:use|call|invoke)\s+the\s+['""`]?[a-z]+_[a-z0-9_]+['""`]?(?:\s+(?:MCP\s+)?(?:function|tool|command))?\b",
            "tell me the details directly",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Replace phrases like "the get_categories command" or "the search_knowledge MCP tool".
        sanitized = Regex.Replace(
            sanitized,
            @"\bthe\s+['""`]?[a-z]+_[a-z0-9_]+['""`]?(?:\s+(?:MCP\s+)?(?:function|tool|command))\b",
            "the assistant",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Replace any remaining snake_case tool names (with optional backticks and optional tool/command/function suffix).
        sanitized = Regex.Replace(
            sanitized,
            @"(?<![\p{L}\p{N}_/])`?[a-z]+(?:_[a-z0-9]+)+`?(?:\s+(?:MCP\s+)?(?:tool|command|function))?(?![\p{L}\p{N}_/])",
            "the assistant",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Strip leaked internal database IDs (e.g., "The expense ID is 4004.", "(ID: 4004)", "with ID 4004").
        sanitized = Regex.Replace(
            sanitized,
            @"\s*(?:The\s+)?(?:expense|category|subcategory)\s+ID\s+is\s+\d+\.?",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        sanitized = Regex.Replace(
            sanitized,
            @"\s*\b(?:expense|category|subcategory)?\s*ID\s*:\s*\d+\.?",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        sanitized = Regex.Replace(
            sanitized,
            @"\s*\(\s*ID\s*:\s*\d+\s*\)",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        sanitized = Regex.Replace(
            sanitized,
            @"\s*\bwith\s+(?:(?:a|an|the)\s+)?(?:expense\s+|category\s+|subcategory\s+)?ID\s*(?:of\s+|is\s+|:?\s*)\d+\b",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return sanitized.Trim();
    }

    public static bool IsKnowledgeQuestion(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var normalized = Regex.Replace(
                message.Trim(),
                @"\s+",
                " ")
            .ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        var mutationPrefixes = new[]
        {
            "add ", "record ", "create ", "update ", "delete ", "remove "
        };

        if (mutationPrefixes.Any(normalized.StartsWith))
        {
            return false;
        }

        var knowledgePrefixes = new[]
        {
            "what information",
            "what details",
            "what do i need",
            "what is needed",
            "how do i ",
            "how can i ",
            "how should i ",
            "how to ",
            "explain how ",
            "tell me how ",
            "guide me ",
            "what does ",
            "do i need ",
            "can i skip ",
            "can i leave ",
            "is this required",
            "is this optional",
            "what is required",
            "what is optional",
            "which fields are required",
            "which fields are optional"
        };

        return knowledgePrefixes.Any(normalized.StartsWith);
    }
}
