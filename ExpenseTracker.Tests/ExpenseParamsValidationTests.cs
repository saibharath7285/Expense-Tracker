using System.ComponentModel.DataAnnotations;
using ExpenseTracker.API.Entities;
using Xunit;

namespace ExpenseTracker.Tests;

public class ExpenseParamsValidationTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void AddExpense_ValidPayload_Passes()
    {
        var model = new AddExpense_Params
        {
            Title = "Team Lunch",
            CategoryId = 1,
            SubCategoryId = 2,
            Amount = 42.50m,
            ExpenseDate = DateTime.UtcNow
        };

        Assert.Empty(Validate(model));
    }

    [Fact]
    public void AddExpense_InvalidValues_Fails()
    {
        var model = new AddExpense_Params
        {
            Title = "",
            CategoryId = 0,
            SubCategoryId = -1,
            Amount = 0m,
            ExpenseDate = DateTime.UtcNow
        };

        var errors = Validate(model);
        Assert.True(errors.Count >= 4);
    }

    [Fact]
    public void DeleteExpense_NonPositiveId_Fails()
    {
        var model = new DeleteExpense_Params { Id = 0 };
        Assert.NotEmpty(Validate(model));
    }
}
