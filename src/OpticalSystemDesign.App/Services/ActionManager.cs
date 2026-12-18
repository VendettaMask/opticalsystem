namespace OpticalSystemDesign.App.Services;

public sealed class ActionManager
{
    private readonly List<AppAction> _actions = new();

    public IReadOnlyList<AppAction> Actions => _actions;

    public event EventHandler<ActionExecutionFailedEventArgs>? ExecutionFailed;

    public AppAction Register(string id, string text, string category, Func<Task> executeAsync,
        Func<string?>? disabledReason = null)
    {
        var action = new AppAction(id, text, category, executeAsync, disabledReason);
        _actions.Add(action);
        return action;
    }

    public AppAction Register(string id, string text, string category, Action execute,
        Func<string?>? disabledReason = null)
    {
        return Register(id, text, category, () =>
        {
            execute();
            return Task.CompletedTask;
        }, disabledReason);
    }

    public AppAction Find(string id)
    {
        return _actions.First(action => action.Id == id);
    }

    public async Task<bool> ExecuteAsync(AppAction action)
    {
        try
        {
            if (action.DisabledReason is not null) return false;
            await action.ExecuteAsync();
            return true;
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Command failed: {action.Id}. {exception}");
            ExecutionFailed?.Invoke(this, new ActionExecutionFailedEventArgs(action, exception));
            return false;
        }
    }

    public IReadOnlyList<AppAction> Search(string query)
    {
        var available = _actions.Where(action => action.DisabledReason is null);
        if (string.IsNullOrWhiteSpace(query))
        {
            return available.ToArray();
        }

        query = query.Trim();
        return available
            .Where(action =>
                action.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                || action.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || action.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || UiLocalization.SupportedLanguages.Any(language =>
                    UiLocalization.Text(action.Text, language.Code).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || UiLocalization.Text(action.Category, language.Code).Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }
}

public sealed record ActionExecutionFailedEventArgs(AppAction Action, Exception Exception);

public sealed record AppAction(string Id, string Text, string Category, Func<Task> ExecuteAsync,
    Func<string?>? GetDisabledReason = null)
{
    public string? DisabledReason => GetDisabledReason?.Invoke();

    public override string ToString()
    {
        return $"{Text} · {Category}";
    }
}
