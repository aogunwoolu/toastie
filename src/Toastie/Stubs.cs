// Temporary: replaced as each part is written.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;

namespace Toastie.Cloud
{
    public sealed class Uploads
    {
        public Uploads(App app) { }
        public bool Configured => false;
        public string ProviderName => "";
        public string? LastError => null;
        public Task<string?> Upload(CaptureItem item) => Task.FromResult<string?>(null);
    }
}




namespace Toastie
{
    public sealed class SettingsWindow : Window { }
    public sealed class HistoryWindow : Window { }
}
