using System;
using System.Collections.Generic;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>The commands of the application by their names, for the menu, the toolbar and the keys.</summary>
/// <remarks>
/// Broiler.UI's own collection of commands runs one and cannot be asked whether it would do anything. So
/// the menu showed every table command as if it could be used outside of a table, and choosing one did
/// nothing at all.
/// </remarks>
internal sealed class WriterCommands
{
    private readonly Dictionary<string, StandardCommand> _commands = new(StringComparer.Ordinal);

    public void Add(StandardCommand command)
    {
        if (!_commands.TryAdd(command.Name, command))
            throw new InvalidOperationException($"There are two commands called '{command.Name}'.");
    }

    public bool Has(string name) => _commands.ContainsKey(name);

    /// <summary>Whether a command would do something now. One that there is not does nothing.</summary>
    public bool CanExecute(string name) => _commands.TryGetValue(name, out StandardCommand? command) && command.CanExecute();

    /// <summary>Runs a command, if it would do something now. True when it has.</summary>
    public bool TryExecute(string name) => _commands.TryGetValue(name, out StandardCommand? command) && command.TryExecute();
}
