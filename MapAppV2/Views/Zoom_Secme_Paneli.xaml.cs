using System.Windows.Controls;

namespace MapAppV2.Views
{
    public partial class Zoom_Secme_Paneli : UserControl
    {
        public event System.EventHandler Indirilecek_Zoom_Degisti_Event;
        public Zoom_Secme_Paneli()
        {
            InitializeComponent();
            // Zoom seviyeleri
            for (int i = 0; i <= 20; i++)
            {
                CmbZoom.Items.Add(i);
            }
            CmbZoom.SelectedIndex = 18; // Varsayılan 18. seviye (index 0'dan başlar)

            // Seçim değişince olayı tetikle
            CmbZoom.SelectionChanged += (s, e) => Indirilecek_Zoom_Degisti_Event?.Invoke(this, System.EventArgs.Empty);
        }
        // Seçilen zoom değerini dışarıya ver
        public int SelectedZoomLevel
        {
            get
            {
                if (CmbZoom.SelectedItem != null)
                    return (int)CmbZoom.SelectedItem;
                return 18;
            }
        }
    }
}