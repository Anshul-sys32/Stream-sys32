namespace StreamSys32.Studio;

// External account identifiers are provider-issued channel/account IDs, not display names.
// CredentialId is an opaque reference; actual keys/tokens must remain in a secure vault.
public sealed record StreamingAccount(Guid Id, string Provider, string ExternalAccountId, string DisplayName, Guid CredentialId);
public enum YouTubeFormat { Unspecified, HorizontalOnly, VerticalOnly, AutomaticDual, CustomDualHorizontal, CustomDualVertical }
// BroadcastGroupId identifies a single confirmed YouTube Studio dual-stream event.
// StreamKeyRef is an opaque vault reference, never the actual key.
public sealed record AccountDestination(Guid DestinationId, Guid AccountId,
    YouTubeFormat Format = YouTubeFormat.Unspecified, Guid? BroadcastGroupId = null, Guid? StreamKeyRef = null);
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
        foreach (var destination in project.Destinations.Where(d => d.Enabled))
        {
            if (!byDestination.TryGetValue(destination.Id, out var binding))
                throw new ArgumentException("Enabled destination requires an account.");
            if (!Enum.IsDefined(binding.Format))
                throw new ArgumentException("Unknown output format.");
            var youtube = string.Equals(byId[binding.AccountId].Provider.Trim(), "youtube", StringComparison.OrdinalIgnoreCase);
            if (!youtube && (binding.Format != YouTubeFormat.Unspecified || binding.BroadcastGroupId.HasValue))
                throw new ArgumentException("YouTube formats require a YouTube account.");
            if (binding.StreamKeyRef == Guid.Empty || binding.BroadcastGroupId == Guid.Empty)
                throw new ArgumentException("Invalid credential or broadcast reference.");
            if (binding.Format != YouTubeFormat.Unspecified)
            {
                var canvas = project.Canvases.Single(c => c.Id == destination.CanvasId);
                var portrait = binding.Format is YouTubeFormat.VerticalOnly or YouTubeFormat.CustomDualVertical;
                bool Aspect(int w, int h) => portrait ? (long)w * 16 == (long)h * 9 : (long)w * 9 == (long)h * 16;
                if (!Aspect(canvas.Width, canvas.Height) || !Aspect(destination.Encoding.Width, destination.Encoding.Height))
                    throw new ArgumentException("Canvas and encoded aspect ratio must match the selected format.");
            }
            publishers.Add(binding);
        }
        var usedKeys = new HashSet<Guid>();
        foreach (var output in publishers)
            if (output.StreamKeyRef is Guid key && !usedKeys.Add(key))
                throw new ArgumentException("Duplicate active stream key reference.");

        foreach (var group in publishers.GroupBy(p => p.AccountId))
        {
            var outputs = group.ToArray();
            bool custom = outputs.Any(p => p.Format is YouTubeFormat.CustomDualHorizontal or YouTubeFormat.CustomDualVertical);
            if (!custom)
            {
                if (outputs.Length != 1 || outputs[0].BroadcastGroupId.HasValue)
                    throw new ArgumentException("One active output per account except a linked YouTube custom dual pair.");
                continue;
            }
            if (outputs.Length != 2 ||
                outputs.Count(p => p.Format == YouTubeFormat.CustomDualHorizontal) != 1 ||
                outputs.Count(p => p.Format == YouTubeFormat.CustomDualVertical) != 1 ||
                outputs[0].BroadcastGroupId is null ||
                outputs[0].BroadcastGroupId != outputs[1].BroadcastGroupId ||
                outputs.Any(p => p.StreamKeyRef is null))
                throw new ArgumentException("Custom dual requires a linked horizontal/vertical pair and distinct key references.");
        }
        return new AccountStreamPlan(encoders, publishers.ToArray());
    }
}
