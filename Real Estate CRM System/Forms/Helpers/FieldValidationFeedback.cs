using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms.Helpers;

/// <summary>
/// Tracks invalid form controls, applies subtle visual highlights/borders consistent with the
/// application theme, clears highlights when the user edits a field, and focuses the first invalid field.
/// </summary>
internal sealed class FieldValidationFeedback
{
    private readonly ResponsiveDialogShell? _shell;
    private readonly Dictionary<Control, Color> _originalBackColors = new();
    private readonly HashSet<Control> _invalidControls = [];
    private readonly HashSet<Control> _hookedParents = [];
    private readonly HashSet<Control> _autoClearAttached = [];
    private readonly Action? _onAutoCleared;

    private Control? _firstInvalid;

    public bool HasErrors => _invalidControls.Count > 0;
    public Control? FirstInvalid => _firstInvalid;

    public FieldValidationFeedback(ResponsiveDialogShell? shell = null, Action? onAutoCleared = null)
    {
        _shell = shell;
        _onAutoCleared = onAutoCleared;
    }

    public void AttachAutoClear(params Control?[] controls)
    {
        foreach (Control? control in controls)
        {
            if (control is null || !_autoClearAttached.Add(control))
            {
                continue;
            }

            switch (control)
            {
                case TextBoxBase tb:
                    tb.TextChanged += (_, _) => ClearControl(tb);
                    break;
                case ComboBox cb:
                    cb.SelectedIndexChanged += (_, _) => ClearControl(cb);
                    cb.TextChanged += (_, _) => ClearControl(cb);
                    break;
                case NumericUpDown num:
                    num.ValueChanged += (_, _) => ClearControl(num);
                    num.TextChanged += (_, _) => ClearControl(num);
                    break;
                case DateTimePicker dtp:
                    dtp.ValueChanged += (_, _) => ClearControl(dtp);
                    break;
                case CheckBox chk:
                    chk.CheckedChanged += (_, _) => ClearControl(chk);
                    break;
                default:
                    control.TextChanged += (_, _) => ClearControl(control);
                    break;
            }
        }
    }

    public void MarkInvalid(Control? control)
    {
        if (control is null || control.IsDisposed)
        {
            return;
        }

        _firstInvalid ??= control;
        if (!_invalidControls.Add(control))
        {
            return;
        }

        if (control is TextBoxBase or ComboBox or NumericUpDown)
        {
            if (!_originalBackColors.ContainsKey(control))
            {
                _originalBackColors[control] = control.BackColor;
            }

            control.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
        }

        if (control.Parent is { IsDisposed: false } parent)
        {
            HookParentPaint(parent);
            parent.Invalidate(Rectangle.Inflate(control.Bounds, 3, 3));
        }
    }

    public void Clear()
    {
        if (_invalidControls.Count == 0)
        {
            _firstInvalid = null;
            return;
        }

        var parentsToInvalidate = new HashSet<Control>();
        foreach (Control ctrl in _invalidControls.ToList())
        {
            RestoreBackground(ctrl);
            if (!ctrl.IsDisposed && ctrl.Parent is { IsDisposed: false } parent)
            {
                parentsToInvalidate.Add(parent);
            }
        }

        _invalidControls.Clear();
        _firstInvalid = null;

        foreach (Control parent in parentsToInvalidate)
        {
            parent.Invalidate();
        }
    }

    public void FocusFirstInvalid()
    {
        Control? target = _firstInvalid;
        if (target is null || target.IsDisposed)
        {
            return;
        }

        _shell?.ScrollControlIntoView(target);
        if (target.CanFocus)
        {
            target.Focus();
        }
    }

    public bool ApplyApiFieldErrors(
        ApiClientException ex,
        IReadOnlyDictionary<string, Control> fieldMap,
        bool focusFirst = true)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ArgumentNullException.ThrowIfNull(fieldMap);

        Clear();
        if (ex.FieldErrors.Count == 0)
        {
            return false;
        }

        bool matched = false;
        foreach (string key in ex.FieldErrors.Keys)
        {
            if (fieldMap.TryGetValue(key, out Control? ctrl))
            {
                MarkInvalid(ctrl);
                matched = true;
            }
        }

        if (matched && focusFirst)
        {
            FocusFirstInvalid();
        }

        return matched;
    }

    public static bool ValidateNumericUpDownMoney(
        NumericUpDown control,
        string fieldLabel,
        out decimal value,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (!InputValidation.TryParsePositiveMoney(control.Text, fieldLabel, required: true, out decimal? parsed, out error) ||
            !parsed.HasValue)
        {
            value = 0m;
            return false;
        }

        value = parsed.Value;
        return true;
    }

    private void ClearControl(Control control)
    {
        bool hadError = _invalidControls.Remove(control);
        if (hadError)
        {
            RestoreBackground(control);
            if (_firstInvalid == control)
            {
                _firstInvalid = _invalidControls.FirstOrDefault();
            }

            if (!control.IsDisposed && control.Parent is { IsDisposed: false } parent)
            {
                parent.Invalidate(Rectangle.Inflate(control.Bounds, 3, 3));
            }
        }

        _onAutoCleared?.Invoke();
    }

    private void RestoreBackground(Control control)
    {
        if (_originalBackColors.TryGetValue(control, out Color original) && !control.IsDisposed)
        {
            control.BackColor = original;
        }
    }

    private void HookParentPaint(Control parent)
    {
        if (!_hookedParents.Add(parent))
        {
            return;
        }

        parent.Paint += (_, e) =>
        {
            if (_invalidControls.Count == 0)
            {
                return;
            }

            using var pen = new Pen(Theme.NegativeDelta, 1.5f);
            foreach (Control ctrl in _invalidControls)
            {
                if (!ctrl.IsDisposed && ctrl.Visible && ctrl.Parent == parent)
                {
                    var rect = Rectangle.Inflate(ctrl.Bounds, 1, 1);
                    e.Graphics.DrawRectangle(pen, rect);
                }
            }
        };
    }
}
