namespace StreamSys32.Studio;

// External account identifiers are provider-issued channel/account IDs, not display names.
// CredentialId is an opaque reference; actual keys/tokens must remain in a secure vault.
public sealed record StreamingAccount(Guid Id, string Provider, string ExternalAccountId, string DisplayName, Guid CredentialId);
public sealed record AccountDestination(Guid DestinationId, Guid AccountId);
public sealed record AccountStreamPlan(IReadOnlyList<EncoderGroup> Encoders, IReadOnlyList<AccountDestination> Publishers);

public static class AccountPlanner
{
    public static AccountStreamPlan Plan(StudioProject project, IReadOnlyList<StreamingAccount> accounts, IReadOnlyList<AccountDestination> bindings)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(bindings);
        var encoders = OutputPlanner.Plan(project);
        var byId = accounts.ToDictionary(a => a.Id);
        var identities = new HashSet<(string, string)>();
        foreach (var account in accounts)
        {
            if (account.Id == Guid.Empty || account.CredentialId == Guid.Empty ||
                string.IsNullOrWhiteSpace(account.Provider) ||
                string.IsNullOrWhiteSpace(account.ExternalAccountId) ||
                string.IsNullOrWhiteSpace(account.DisplayName))
                throw new ArgumentException("Incomplete account metadata.");
            if (!identities.Add((account.Provider.Trim().ToUpperInvariant(), account.ExternalAccountId.Trim())))
                throw new ArgumentException("Duplicate provider account.");
        }
        var byDestination = bindings.ToDictionary(b => b.DestinationId);
        var known = project.Destinations.Select(d => d.Id).ToHashSet();
        foreach (var binding in bindings)
            if (!known.Contains(binding.DestinationId) || !byId.ContainsKey(binding.AccountId))
                throw new ArgumentException("Unknown account or destination.");
        var publishers = new List<AccountDestination>();
        var selectedAccounts = new HashSet<Guid>();
        foreach (var destination in project.Destinations.Where(d => d.Enabled))
        {
            if (!byDestination.TryGetValue(destination.Id, out var binding))
                throw new ArgumentException("Enabled destination requires an account.");
            if (!selectedAccounts.Add(binding.AccountId))
                throw new ArgumentException("One active destination per account in this session.");
            publishers.Add(binding);
        }
        return new AccountStreamPlan(encoders, publishers.ToArray());
    }
}
