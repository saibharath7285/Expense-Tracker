using ExpenseTracker.API.Contracts;
using ExpenseTracker.API.Services;

namespace ExpenseTracker.API.AppStart
{
    public static class ServiceRegistration
    {
        public static IServiceCollection RegisterServices(this IServiceCollection services, IConfiguration configuration)
        {
            var provider = configuration["Database:Provider"] ?? "SqlServer";
            if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
            {
                services.AddScoped<IExpenseTrackerService, PostgresExpenseTrackerService>();
            }
            else
            {
                services.AddScoped<IExpenseTrackerService, ExpenseTrackerService>();
            }

            services.AddHttpClient<ICopilotService, GeminiCopilotService>();
            return services;
        }
    }
}
