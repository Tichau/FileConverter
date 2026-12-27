// <copyright file="DocumentDpiTextBox.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Controls
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Data;
    using System.Windows.Input;

    /// <summary>
    /// Edit the resolution of the documents of the preset in the data context.
    /// The value is applied while it is typed, so it is not lost and can't be applied to another preset when the selection changes. A normal
    /// binding is not enough: "120" would be kept after typing "1200", which is not valid.
    /// </summary>
    public class DocumentDpiTextBox : TextBox
    {
        private const string SettingsKey = ConversionPreset.ConversionSettingKeys.DocumentDpi;
        private const int Minimum = 72;
        private const int Maximum = 600;

        // The value before the edition, then the valid ones typed since.
        private readonly List<string> validValues = new List<string>();

        private ConversionPreset preset;
        private bool isUpdating;

        public DocumentDpiTextBox()
        {
            this.SetResourceReference(FrameworkElement.StyleProperty, typeof(TextBox));

            // WPF needs a binding to display an error.
            this.SetBinding(FrameworkElement.TagProperty, new Binding());
            this.DataContextChanged += this.OnDataContextChanged;
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs args)
        {
            this.StartEdition();
            base.OnGotKeyboardFocus(args);
        }

        protected override void OnTextChanged(TextChangedEventArgs args)
        {
            base.OnTextChanged(args);

            if (this.isUpdating || this.preset == null)
            {
                return;
            }

            string text = this.Text;
            if (DocumentDpiTextBox.IsValid(text))
            {
                this.validValues.Add(text);
                this.Apply(text);
            }
            else
            {
                // Forget the values that were only the beginning of this text.
                while (this.validValues.Count > 1 && text.StartsWith(this.validValues[this.validValues.Count - 1], StringComparison.Ordinal))
                {
                    this.validValues.RemoveAt(this.validValues.Count - 1);
                }

                // The other one is kept: it is not the beginning of what is typed next.
                this.validValues.RemoveRange(0, this.validValues.Count - 1);
                this.Apply(this.validValues[0]);
            }

            this.ShowError(!DocumentDpiTextBox.IsValid(text));
        }

        private static bool IsValid(string text)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= Minimum && value <= Maximum;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (this.preset != null)
            {
                PropertyChangedEventManager.RemoveHandler(this.preset, this.OnPresetPropertyChanged, nameof(ConversionPreset.Settings));
            }

            this.preset = args.NewValue as ConversionPreset;
            if (this.preset != null)
            {
                PropertyChangedEventManager.AddHandler(this.preset, this.OnPresetPropertyChanged, nameof(ConversionPreset.Settings));
                this.Refresh();

                // Clear the undo history: it contains the values of the previous preset.
                this.IsUndoEnabled = false;
                this.IsUndoEnabled = true;
            }
        }

        private void OnPresetPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            if (!this.isUpdating && this.preset.GetSettingsValue(SettingsKey) != this.Text)
            {
                this.Refresh();
            }
        }

        private void StartEdition()
        {
            this.validValues.Clear();
            this.validValues.Add(this.preset?.GetSettingsValue(SettingsKey) ?? string.Empty);
        }

        private void Refresh()
        {
            this.StartEdition();
            this.isUpdating = true;
            this.Text = this.validValues[0];
            this.isUpdating = false;
            this.ShowError(!DocumentDpiTextBox.IsValid(this.Text));
        }

        private void Apply(string value)
        {
            if (this.preset.GetSettingsValue(SettingsKey) == value)
            {
                return;
            }

            // Also moves the slider.
            this.isUpdating = true;
            this.preset.Settings = new ConversionSettingsOverride(SettingsKey, value);
            this.isUpdating = false;
        }

        private void ShowError(bool isVisible)
        {
            BindingExpression binding = this.GetBindingExpression(FrameworkElement.TagProperty);
            if (binding == null)
            {
                return;
            }

            if (isVisible)
            {
                string message = $"Enter a whole number from {Minimum} to {Maximum}.";
                Validation.MarkInvalid(binding, new ValidationError(new ExceptionValidationRule(), binding, message, null));
            }
            else
            {
                Validation.ClearInvalid(binding);
            }
        }
    }
}
