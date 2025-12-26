using System;
using System.Collections.Generic;
using System.Windows.Controls;
using GMap.NET;

namespace MapAppV2.Views
{
    public partial class Hazir_Harita_Secim_Paneli : UserControl
    {
        // Ana pencereye haber veren event
        public event EventHandler<PointLatLng> Hazir_Harita_Degisti;

        public Hazir_Harita_Secim_Paneli()
        {
            InitializeComponent();
            KonumlariYukle();
        }

        private void KonumlariYukle()
        {
            List<KonumVerisi> konumlar = new List<KonumVerisi>
            {
                new KonumVerisi { Ad = "Seçiniz...", Koordinat = PointLatLng.Empty },
                new KonumVerisi { Ad = "İstanbul", Koordinat = new PointLatLng(41.0082, 28.9784) },
                new KonumVerisi { Ad = "Ankara", Koordinat = new PointLatLng(39.9334, 32.8597) },
                new KonumVerisi { Ad = "Çorlu", Koordinat = new PointLatLng(41.1392, 27.9192) },
                new KonumVerisi { Ad = "Keşan", Koordinat = new PointLatLng(40.8557, 26.6322) }
            };

            CmbKonumlar.ItemsSource = konumlar;
            CmbKonumlar.SelectedIndex = 0;
        }

        private void CmbKonumlar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbKonumlar.SelectedItem is KonumVerisi secilen && secilen.Koordinat != PointLatLng.Empty)
            {
                // Seçilen koordinatı ana pencereye fırlat
                Hazir_Harita_Degisti?.Invoke(this, secilen.Koordinat);
            }
        }

        // Listede görünecek küçük sınıf
        public class KonumVerisi
        {
            public string Ad { get; set; }
            public PointLatLng Koordinat { get; set; }
        }
    }
}