using System;
using System.Security.Cryptography;
using System.Windows.Controls;

namespace MapAppV2.Views
{
    public partial class Harita_Turu_Secim_Paneli : UserControl
    {
        // MainWindow'a haber vermek için evemt
        public event EventHandler<string> Harita_Turu_Degisti_Event;
        public Harita_Turu_Secim_Paneli()
        {
            InitializeComponent();
        }

        private void CmbProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbProvider.SelectedItem is ComboBoxItem item)
            {
                Harita_Turu_Degisti_Event?.Invoke(this, item.Content.ToString());   //olayı tetikle
            }
        }
    }
}
