using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using GMap.NET;
using MapAppV2.Models;
using MaterialDesignThemes.Wpf; // PackIconKind için 
using MapAppV2.Models;

namespace MapAppV2.Views
{
    public partial class Ayar_Paneli : UserControl
    {
        // --- EVENTLER ---
        public event EventHandler Indirme_Tiklandi_Event;
        public event EventHandler Temizle_Tiklandi;

        public event EventHandler Durdur_Tiklandi_Event;
        public event EventHandler Iptal_Tiklandi_Event;
        public event EventHandler GeriAl_Tiklandi;

        // Ekrana basılacak canlı liste
        public ObservableCollection<Koordinat_Noktalari> Waypoints { get; set; } = new ObservableCollection<Koordinat_Noktalari>();

        // Duraklatma durumu takibi
        private bool isPaused = false;

        public Ayar_Paneli()
        {
            InitializeComponent();

            // DataGrid'in kaynağını listeye bağla
            GridWaypoints.ItemsSource = Waypoints;
        }

        // --- LİSTE METOTLARI ---

        // Yeni nokta ekleme
        public void Listeye_Koordinat_Ekle(PointLatLng point)
        {
            Waypoints.Add(new Koordinat_Noktalari
            {
                Index = Waypoints.Count + 1,
                Latitude = point.Lat.ToString("F6"),
                Longitude = point.Lng.ToString("F6")
            });
        }

        // Listeyi sıfırlama
        public void Listeyi_Temizle()
        {
            Waypoints.Clear();
        }

        public void Durum_Metni_Guncelle(string message)
        {
            Lbl_Durum.Text = "Durum: " + message;
        }

        // --- BUTON OLAYLARI ---

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            Temizle_Tiklandi?.Invoke(this, EventArgs.Empty);
        }

        private void BtnDownload_Click(object sender, RoutedEventArgs e)
        {
            Indirme_Tiklandi_Event?.Invoke(this, EventArgs.Empty);
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            GeriAl_Tiklandi?.Invoke(this, EventArgs.Empty);
        }

        // --- DURAKLAT VE İPTAL BUTONLARI ---

        private void BtnPause_Click(object sender, RoutedEventArgs e)
        {
            isPaused = !isPaused; // Durumu tersine çevir
            DuraklatButonunuGüncelle();
            Durdur_Tiklandi_Event?.Invoke(this, EventArgs.Empty);
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Iptal_Tiklandi_Event?.Invoke(this, EventArgs.Empty);
        }

        // --- ARAYÜZ YÖNETİM ---

        // İndirme başladığında veya bittiğinde butonları değiştir
        public void İndirmeDurumunuAyarla(bool downloading)
        {
            if (downloading)
            {
                if (BtnDownload != null) BtnDownload.Visibility = Visibility.Collapsed;
                if (BtnClear != null) BtnClear.Visibility = Visibility.Collapsed;
                if (GridDownloadingControls != null) GridDownloadingControls.Visibility = Visibility.Visible;

                isPaused = false;
                DuraklatButonunuGüncelle();
            }
            else
            {
                if (BtnDownload != null) BtnDownload.Visibility = Visibility.Visible;
                if (BtnClear != null) BtnClear.Visibility = Visibility.Visible; // Geri getir

                if (GridDownloadingControls != null) GridDownloadingControls.Visibility = Visibility.Collapsed;
            }
        }

        // Duraklat butonunun rengini ve ikonunu değiştirir
        private void DuraklatButonunuGüncelle()
        {
            if (isPaused)
            {
                TxtPause.Text = "DEVAM ET";
                IconPause.Kind = PackIconKind.Play;
                BtnPause.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Green);
                BtnPause.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Green);
            }
            else
            {
                TxtPause.Text = "DURAKLAT";
                IconPause.Kind = PackIconKind.Pause;
                BtnPause.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Orange);
                BtnPause.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Orange);
            }
        }

        // Seçilen formatı döndüren özellik
        public string SelectedFileExtension
        {
            get
            {
                // ComboBox'ın adı XAML'de "CmbDosyaFormati" ise:
                // 0. index = JPEG, 1. index = TIFF
                if (CmbDosyaFormati.SelectedIndex == 0)
                    return ".jpg";
                else
                    return ".tif";
            }
        }

        // İlerleme çubuğunu güncelle (0-100)
        public void UpdateProgress(İndirme_İlerleme_Bilgisi info)
        {
            // Çubuk gizliyse göster
            if (ProgBar.Visibility != Visibility.Visible)
                ProgBar.Visibility = Visibility.Visible;
                TxtHiz.Visibility = Visibility.Visible;
                TxtYuzde.Visibility = Visibility.Visible;

            ProgBar.Value = info.Yuzde;

            TxtYuzde.Text = $"%{info.Yuzde:F1}"; 
            TxtHiz.Text = info.HizMetni;         

        }

        // İşlem bitince çubuğu sıfırla ve gizle
        public void ResetProgress()
        {
            ProgBar.Value = 0;

            // Her şeyi gizle
            ProgBar.Visibility = Visibility.Collapsed;
            TxtHiz.Visibility = Visibility.Collapsed;
            TxtYuzde.Visibility = Visibility.Collapsed;

            TxtHiz.Text = "";
            TxtYuzde.Text = "";
        }

        // Tahmini boyut bilgisini güncelle
        public void Boyut_Bilgisi_Guncelle(string sizeText, bool isWarning)
        {
            Lbl_Boyut.Text = sizeText;
            if (isWarning)
                Lbl_Boyut.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.OrangeRed);
            else
                Lbl_Boyut.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.LightGreen);
        }

        // --- ARAYÜZ KİLİTLEME (İNDİRME SIRASINDA) ---
        public void ArayuzuKilitle(bool kilitliMi)
        {
            // Eğer kilitliyse (indirme varsa), butonlar pasif olsun (False)
            // kilitli değilse (bitti), butonlar aktif olsun (True)
            bool aktifMi = !kilitliMi;

            BtnClear.IsEnabled = aktifMi;

            // Format ve Liste de değişmesin
            CmbDosyaFormati.IsEnabled = aktifMi;
            GridWaypoints.IsEnabled = aktifMi;

            // Bölme ayarlarını kilitle
            if (ChkSplit != null) ChkSplit.IsEnabled = aktifMi;
            if (GridSplitOptions != null && ChkSplit.IsChecked == true) GridSplitOptions.IsEnabled = aktifMi;

            // Kilitliyse durumu bildir
            if (kilitliMi)
            {
            }
        }

        // --- BÖLME İŞLEMİ METOTLARI ---

        // Bölme açık mı
        public bool IsSplitEnabled => ChkSplit.IsChecked == true;

        // Kod ile bölme modunu açmak için (CheckBox'ı tikler)
        public void Parcalara_Bol(bool isActive)
        {
            if (ChkSplit != null)
                ChkSplit.IsChecked = isActive;
        }

        // X değerini oku (Hata varsa 1 döner)
        public int GetGridX()
        {
            if (TxtGridX != null && int.TryParse(TxtGridX.Text, out int val) && val > 0) 
                return val;

            return 1;
        }

        // Y değerini oku (Hata varsa 1 döner)
        public int GetGridY()
        {
            if (TxtGridY != null && int.TryParse(TxtGridY.Text, out int val) && val > 0) return val;
            return 1;
        }

        // CheckBox değişince Grid'i aç/kapa
        private void ChkSplit_Changed(object sender, RoutedEventArgs e)
        {
            if (GridSplitOptions != null)
            {
                GridSplitOptions.IsEnabled = (ChkSplit.IsChecked == true);
            }
        }

        // --- GERİ AL BUTONU GÖRÜNÜRLÜK AYARI ---
        public void GeriAlButonunuGoster(bool gosterilsinMi)
        {
            if (BtnUndo != null)
            {
                if (gosterilsinMi)
                    BtnUndo.Visibility = Visibility.Visible;
                else
                    BtnUndo.Visibility = Visibility.Collapsed; 
            }
        }

        // Piksel bilgisini güncelle
        public void Piksel_Bilgisi_Guncelle(string text)
        {
            if (Lbl_Piksel != null)
            {
                Lbl_Piksel.Text = text;
            }
        }
    }
}