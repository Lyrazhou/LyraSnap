using System;

namespace TrayCapture;

// Only modifier states and configured F12 combinations are retained; no typed text is stored.
internal sealed class F12KeyMatcher
{
    private readonly bool[] _down = new bool[256];
    private bool _f12Down, _consumeF12;
    internal void Seed(int virtualKey, bool pressed) { if ((uint)virtualKey < _down.Length) _down[virtualKey] = pressed; }
    internal uint Modifiers => ((_down[0xA4] || _down[0xA5]) ? 1u : 0u)
        | ((_down[0xA2] || _down[0xA3]) ? 2u : 0u)
        | ((_down[0xA0] || _down[0xA1]) ? 4u : 0u)
        | ((_down[0x5B] || _down[0x5C]) ? 8u : 0u);

    internal (bool Consume, int TriggerId) Process(int key, uint scanCode, uint flags, bool pressed, F12Binding[] bindings)
    {
        if (key == 0x10) key = scanCode == 0x36 ? 0xA1 : 0xA0;
        else if (key == 0x11) key = (flags & 1) != 0 ? 0xA3 : 0xA2;
        else if (key == 0x12) key = (flags & 1) != 0 ? 0xA5 : 0xA4;
        if (key is 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C)
        {
            _down[key] = pressed;
            return (false, 0);
        }
        if (key != 0x7B) return (false, 0); // VK_F12 only
        if (!pressed)
        {
            bool consumed = _consumeF12;
            _f12Down = _consumeF12 = false;
            return (consumed, 0);
        }
        if (_f12Down) return (_consumeF12, 0);
        _f12Down = true;
        uint modifiers = Modifiers;
        foreach (F12Binding binding in bindings)
        {
            if (binding.Modifiers != modifiers) continue;
            _consumeF12 = true;
            return (true, binding.Id);
        }
        return (false, 0);
    }
}

internal readonly record struct F12Binding(int Id, uint Modifiers);
