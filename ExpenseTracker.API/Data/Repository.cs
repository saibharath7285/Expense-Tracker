using System.Text.RegularExpressions;
using ExpenseTracker.API.Contracts;
using ExpenseTracker.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.API.Data
{
    public class Repository<TEntity> : IRepositoryAsync<TEntity> where TEntity : class
    {
        private static readonly Regex SafeStoredProcedureName = new(@"^[a-zA-Z0-9_.]+$", RegexOptions.Compiled);
        private readonly DatabaseContext _context;

        public Repository(DatabaseContext context)
        {
            _context = context;
        }

        public async Task<List<TEntity>> ExecuteStoredProcedureAsync(string spName, StoredProcedureParams? spParams = null)
        {
            if (string.IsNullOrWhiteSpace(spName) || !SafeStoredProcedureName.IsMatch(spName))
            {
                throw new ArgumentException($"Invalid stored procedure name: '{spName}'.", nameof(spName));
            }

            if (spParams == null)
            {
#pragma warning disable EF1002 // spName is strictly validated against SafeStoredProcedureName regex
                return await _context.Set<TEntity>().FromSqlRaw($"EXEC {spName}").ToListAsync();
#pragma warning restore EF1002
            }

            var sqlParams = spParams.AsSqlParameters();
            var paramNames = sqlParams.Select(p => p.ParameterName).ToArray();
            var query = $"EXEC {spName} {string.Join(", ", paramNames)}";

#pragma warning disable EF1002 // spName is strictly validated and all values are parameterized via SqlParameter
            return await _context.Set<TEntity>().FromSqlRaw(query, sqlParams).ToListAsync();
#pragma warning restore EF1002
        }
    }
}