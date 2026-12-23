using ExpenseTracker.API.Services;
using Xunit;

namespace ExpenseTracker.Tests;

public class CopilotResponseSanitizerTests
{
    [Fact]
    public void Sanitize_RemovesInternalToolNames()
    {
        var raw = "Please call the `get_categories` tool before adding an expense.";
        var result = CopilotResponseSanitizer.Sanitize(raw);

        Assert.DoesNotContain("get_categories", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_RemovesLeakedDatabaseIds()
    {
        var raw = "Updated your lunch expense (ID: 4004). The expense ID is 4004.";
        var result = CopilotResponseSanitizer.Sanitize(raw);

        Assert.DoesNotContain("4004", result);
        Assert.DoesNotContain("expense ID", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("What information is needed to add an expense?", true)]
    [InlineData("How do I update an expense?", true)]
    [InlineData("Which fields are optional?", true)]
    [InlineData("Add an expense: $20 for lunch", false)]
    [InlineData("Delete the taxi expense", false)]
    [InlineData("What is my spending summary?", false)]
    public void IsKnowledgeQuestion_ClassifiesCorrectly(string prompt, bool expected)
    {
        var actual = CopilotResponseSanitizer.IsKnowledgeQuestion(prompt);
        Assert.Equal(expected, actual);
    }
}
