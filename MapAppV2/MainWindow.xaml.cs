using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.WindowsPresentation;
using MapAppV2.Models;
using MapAppV2.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MapAppV2
{
    public partial class MainWindow : Window
    {
        // --- DEĞİŞKENLER ---
        private bool ciziliyor_mu = false;

        // İndirme yapılıyor mu kontrolü
        private bool indirme_var_mi = false;

        // --- ORTA TUŞ SÜRÜKLEME İÇİN DEĞİŞKENLER ---
        private bool  surukleniyor_mu = false; // Sürüklüyor muyum
        private Point ilk_mouse_koordinati_xy; // İlk mouse konumu

        private GMapMarker secili_marker = null;   // O an tuttuğumuz kırmızı nokta
        private bool marker_surukleniyor_mu = false; // Nokta taşıyor muyuz?

        private PointLatLng ilk_tiklanan_nokta_latlng; // Dikdörtgen başlangıcı

        private List<PointLatLng> indirilecek_cokgen_noktalari = new List<PointLatLng>(); // Çokgen noktaları
        private List<PointLatLng> indirilecek_dikdortgen_noktalari = new List<PointLatLng>(); // Çokgen noktaları


        // Görsel Nesneler 
        private GMapPolygon cokgen_alani;
        private GMapPolygon dikdortgen_alani;

        //İptal ve duraklatma
        private CancellationTokenSource _iptal_tokeni;
        private ManualResetEventSlim _durdurma_eventi;


        // Eklenen noktaların geçmişini tutar (Son giren ilk çıkar)
        private Stack<PointLatLng> ekleme_gecmisi = new Stack<PointLatLng>();

        // -------------------

        public MainWindow()
        {
            InitializeComponent();

            // Olayları Bağla
            Harita_Secim_Paneli.Harita_Turu_Degisti_Event    += Harita_Turu_Degistir;
            Ayar_Paneli.Indirme_Tiklandi_Event               += Harita_Indir;
            Ayar_Paneli.Temizle_Tiklandi                     += Noktalari_Temizle;
            Ayar_Paneli.GeriAl_Tiklandi += Son_Noktayi_Geri_Al;
            Hazir_Harita_Paneli.Hazir_Harita_Degisti         += Hazir_Harita_Degistir;
            Ana_Harita.OnMapZoomChanged                      += Zoom_Gostergesi_Guncelle; // Zoom göstergesi için olay


            Zoom_Secme_Paneli.Indirilecek_Zoom_Degisti_Event      += (s, e) => Indirme_Boyut_Hesapla_ve_Goster(); // Zoom değişince boyutu tekrar hesapla

            Ayar_Paneli.Durdur_Tiklandi_Event    += (s, e) =>
            {
                if (_durdurma_eventi != null)
                {
                    if (_durdurma_eventi.IsSet) _durdurma_eventi.Reset(); //Duraklat
                    else _durdurma_eventi.Set(); //Devam et
                }
            };

            Ayar_Paneli.Iptal_Tiklandi_Event   += (s, e) =>
            {
                if (MessageBox.Show("İndirme iptal edilecek. Emin misiniz?", "İptal", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    _iptal_tokeni?.Cancel(); // İptal sinyali gönder
                }
            };

            // Uygulama kapanırken
            this.Closed += MainWindow_Closed;

            Ana_Harita.OnMapZoomChanged += () =>
            {
                if (radio_Cokgen.IsChecked == true) Cokgen_Ciz();
            };
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            System.Net.ServicePointManager.DefaultConnectionLimit = 1000;
            System.Net.ServicePointManager.Expect100Continue = false;

            // 1. Önbellek ve İnternet Modu
            GMaps.Instance.Mode = AccessMode.ServerAndCache;

            // 2. Kimlik gizleme
            // Kendimi en güncel Google Chrome gibi tanıtıyorum
            GMapProvider.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

            // 3. Başlangıç Haritası
            Ana_Harita.MapProvider = GMapProviders.GoogleSatelliteMap;

            // 4. Konum ve Zoom
            Ana_Harita.Position = new PointLatLng(39.0, 35.0);  //türkiye açılsın ilk açılışta
            Ana_Harita.ShowCenter = false;

            Ana_Harita.Zoom = 6;
            Ana_Harita.MinZoom = 0;
            Ana_Harita.MaxZoom = 20;
            
            // Haritayı sürüklemek için 
            Ana_Harita.CanDragMap = false;
            Ana_Harita.DragButton = MouseButton.Middle;

            Ana_Harita.MouseWheelZoomType = GMap.NET.MouseWheelZoomType.MousePositionWithoutCenter;

            // Zoom göstergesini ilk açılışta güncelle
            Ekranda_Zoom_Goster();

            // Varsayılan olarak dikdörtgen seçiliyse gizli başlar
            if (radio_Cokgen.IsChecked == true)
                Ayar_Paneli.GeriAlButonunuGoster(true);
            else
                Ayar_Paneli.GeriAlButonunuGoster(false);
        }

        private void Harita_Turu_Degistir(object sender, string e)
        {
            // Önce varsayılan olarak Google varsayalım 
            int yeni_min_zoom = 0;
            GMapProvider secilen_saglayici = GMapProviders.GoogleSatelliteMap;

            // --- GOOGLE ---
            if (e.Contains("Google"))
            {
                yeni_min_zoom = 0; // Google 0'ı destekler

                if (e == "Google Satellite") secilen_saglayici = GMapProviders.GoogleSatelliteMap;
                else if (e == "Google Maps") secilen_saglayici = GMapProviders.GoogleMap;
                else if (e == "Google Hybrid") secilen_saglayici = GMapProviders.GoogleHybridMap;
            }
            // --- BING ---
            else if (e.Contains("Bing"))
            {
                yeni_min_zoom = 1; // Bing 0'da hata verir, en az 1 olmalı

                if (e == "Bing Satellite") secilen_saglayici = GMapProviders.BingSatelliteMap;
                else if (e == "Bing Hybrid") secilen_saglayici = GMapProviders.BingHybridMap;
                else if (e == "Bing Maps") secilen_saglayici = GMapProviders.BingMap;
            }

            // 1. Sağlayıcıyı değiştir
            Ana_Harita.MapProvider = secilen_saglayici;

            // 2. Min zoom ayarını güncelle
            Ana_Harita.MinZoom = yeni_min_zoom;

            // Eğer kullanıcı şu an 0. seviyedeyse ve Binge geçtiyse, harita siyah kalmasın diye onu zorla 1. seviyeye itiyorum
            if (Ana_Harita.Zoom < yeni_min_zoom)
            {
                Ana_Harita.Zoom = yeni_min_zoom;
            }
        }

        private async void Noktalari_Temizle(object sender, EventArgs e)
        {
            Cizim_Temizle();
            Ayar_Paneli.Durum_Metni_Guncelle("Seçim temizlendi.");

            await System.Threading.Tasks.Task.Delay(2000);

            if (!indirme_var_mi)
            {
                Ayar_Paneli.Durum_Metni_Guncelle("Sistem Hazır");
            }
        }

        private void Cizim_Temizle()
        {
            if (Ana_Harita != null) 
                Ana_Harita.Markers.Clear();

            if (indirilecek_dikdortgen_noktalari != null) 
                indirilecek_dikdortgen_noktalari.Clear();

            if (indirilecek_cokgen_noktalari != null)
                indirilecek_cokgen_noktalari.Clear();

            cokgen_alani = null;
            dikdortgen_alani = null;
            ciziliyor_mu = false;

            secili_marker = null;
            marker_surukleniyor_mu = false;


            if (Ayar_Paneli != null)
            {
                Ayar_Paneli.Listeyi_Temizle();
            }

            ekleme_gecmisi.Clear();

        }



        // --- HERHANGİ BİR MOUSE TUŞUNA TIKLAMA ---
        private void Haritada_Mouse_Tiklandi(object sender, MouseButtonEventArgs e)
        {          

            // --- ORTA TUŞ (SÜRÜKLEME BAŞLAT) ---
            if (e.ChangedButton == MouseButton.Middle)
            {
                surukleniyor_mu = true;
                ilk_mouse_koordinati_xy = e.GetPosition(Ana_Harita);
                Ana_Harita.CaptureMouse();
                return;
            }

            // --- SOL TUŞ ---
            if (e.ChangedButton == MouseButton.Left)
            {

                if (indirme_var_mi)
                    return;

                Point p = e.GetPosition(Ana_Harita);
                PointLatLng tiklanan_nokta = Ana_Harita.FromLocalToLatLng((int)p.X, (int)p.Y);

                // --- 1. NOKTA KAYDIRMA KONTROLÜ ---
                if (radio_Cokgen.IsChecked == true && indirilecek_cokgen_noktalari.Count > 0)
                {
                    foreach (var marker in Ana_Harita.Markers)
                    {
                        if (marker is GMapMarker m && m.Shape is Ellipse)
                        {
                            var markerPixel = Ana_Harita.FromLatLngToLocal(m.Position);
                            if (Math.Abs(p.X - markerPixel.X) < 15 && Math.Abs(p.Y - markerPixel.Y) < 15)
                            {
                                secili_marker = m;
                                marker_surukleniyor_mu = true;
                                return;
                            }
                        }
                    }
                }

                // --- 2. NOKTA EKLEME ---

                // DİKDÖRTGEN MODU
                if (radio_Dikdortgen.IsChecked == true)
                {
                    ciziliyor_mu = true;
                    ilk_tiklanan_nokta_latlng = tiklanan_nokta;
                    Cizim_Temizle();
                    ciziliyor_mu = true;
                }

                // ÇOKGEN MODU
                else if (radio_Cokgen.IsChecked == true)
                {
                    // 1. Akıllı ekleme metodunu çağır 
                    Noktayi_En_Uygun_Yere_Ekle(tiklanan_nokta);

                    ekleme_gecmisi.Push(tiklanan_nokta);

                    // 2. Listeyi güncelle
                    Ayar_Paneli.Listeyi_Temizle();
                    foreach (var nokta in indirilecek_cokgen_noktalari)
                    {
                        Ayar_Paneli.Listeye_Koordinat_Ekle(nokta);
                    }

                    // 3.Noktaları sıfırdan Çiz 
                    Ana_Harita.Markers.Clear();

                    // Şekli tekrar ekle
                    if (cokgen_alani != null) Ana_Harita.Markers.Add(cokgen_alani);

                    // Noktaları doğru sırayla tekrar ekle ve etiketle
                    for (int i = 0; i < indirilecek_cokgen_noktalari.Count; i++)
                    {
                        GMapMarker pointMarker = new GMapMarker(indirilecek_cokgen_noktalari[i]);
                        pointMarker.Tag = i; // Doğru sırayı ver 

                        Ellipse dot = new Ellipse();
                        dot.Width = 15; dot.Height = 15;
                        dot.Fill = Brushes.OrangeRed; dot.Stroke = Brushes.White;
                        dot.StrokeThickness = 2;
                        dot.IsHitTestVisible = false;

                        pointMarker.Shape = dot;
                        Ana_Harita.Markers.Add(pointMarker);
                    }

                    // 4. Çizimi Güncelle
                    Cokgen_Ciz();
                    Indirme_Boyut_Hesapla_ve_Goster();
                }
            }
        }

        // mouse hareket ettirildiğinde
        private void Haritada_Mouse_Hareketi(object sender, MouseEventArgs e)
        {
            //if (indirme_var_mi) return;

            Point mouse_koordinat_xy = e.GetPosition(Ana_Harita);
            PointLatLng mouse_koordinat_latlng = Ana_Harita.FromLocalToLatLng((int)mouse_koordinat_xy.X, (int)mouse_koordinat_xy.Y);

            // Koordinat bilgisi her zaman güncellensin
            Label_Koordinat.Text = $"Lat: {mouse_koordinat_latlng.Lat:F6}, Lng: {mouse_koordinat_latlng.Lng:F6}";

            // --- NOKTA TAŞIMA (drag ve drop) ---
            if (!indirme_var_mi && marker_surukleniyor_mu && secili_marker != null && e.LeftButton == MouseButtonState.Pressed)
            {
                PointLatLng eski_konum = secili_marker.Position;
                int index = indirilecek_cokgen_noktalari.IndexOf(eski_konum);

                if (index != -1)
                {
                    Geri_Al_Hafizasini_Guncelle(eski_konum, mouse_koordinat_latlng);
                    indirilecek_cokgen_noktalari[index] = mouse_koordinat_latlng;
                    secili_marker.Position = mouse_koordinat_latlng;
                    Cokgen_Ciz();
                    Indirme_Boyut_Hesapla_ve_Goster();
                }
                return;
            }

            // --- ORTA TUŞ HARİTA KAYDIRMA ---
            // İndirme olsa bile çalışsın
            if (surukleniyor_mu && e.MiddleButton == MouseButtonState.Pressed)
            {
                Point son_mouse_koordinati_xy = e.GetPosition(Ana_Harita);
                double X_ekseni_farki = son_mouse_koordinati_xy.X - ilk_mouse_koordinati_xy.X;
                double Y_ekseni_farki = son_mouse_koordinati_xy.Y - ilk_mouse_koordinati_xy.Y;

                GPoint harita_merkez_konumu_px = Ana_Harita.FromLatLngToLocal(Ana_Harita.Position);
                harita_merkez_konumu_px.X -= (long)X_ekseni_farki;
                harita_merkez_konumu_px.Y -= (long)Y_ekseni_farki;

                Ana_Harita.Position = Ana_Harita.FromLocalToLatLng((int)harita_merkez_konumu_px.X, (int)harita_merkez_konumu_px.Y);

                try { Ana_Harita.UpdateLayout(); } catch { }

                ilk_mouse_koordinati_xy = son_mouse_koordinati_xy;
                return;
            }

            // --- DİKDÖRTGEN ÇİZİMİ ---
            if (!indirme_var_mi && ciziliyor_mu && radio_Dikdortgen.IsChecked == true) //indirme varsa çizime izin verme
            {
                Dikdortgen_Ciz(ilk_tiklanan_nokta_latlng, mouse_koordinat_latlng);
            }
        }

        // --- GERİ ALMA İŞLEMİ ---
        private void Son_Noktayi_Geri_Al(object sender, EventArgs e)
        {
            // Sadece çokgen modunda ve geçmişte nokta varsa çalışır
            if (radio_Cokgen.IsChecked == true && ekleme_gecmisi.Count > 0)
            {
                // 1. En son eklenen noktayı hafızadan çağır
                PointLatLng silinecek_nokta = ekleme_gecmisi.Pop();

                // 2. Bu noktayı ana listeden bul ve sil
                indirilecek_cokgen_noktalari.Remove(silinecek_nokta);

                // 3. Haritayı temizle ve kalanları yeniden çiz 
                Ana_Harita.Markers.Clear();

                if (indirilecek_cokgen_noktalari.Count > 0)
                {
                    if (cokgen_alani != null) Ana_Harita.Markers.Add(cokgen_alani);

                    // Noktaları (Markerları) tekrar ekle
                    for (int i = 0; i < indirilecek_cokgen_noktalari.Count; i++)
                    {
                        PointLatLng nokta = indirilecek_cokgen_noktalari[i];
                        GMapMarker pointMarker = new GMapMarker(nokta);
                        pointMarker.Tag = i;

                        Ellipse dot = new Ellipse();
                        dot.Width = 15; dot.Height = 15;
                        dot.Fill = Brushes.OrangeRed; dot.Stroke = Brushes.White;
                        dot.StrokeThickness = 2;
                        dot.IsHitTestVisible = false;

                        pointMarker.Shape = dot;
                        Ana_Harita.Markers.Add(pointMarker);
                    }
                }
                else
                {
                    cokgen_alani = null;
                }

                // 4. Sağ paneli güncelle
                Ayar_Paneli.Listeyi_Temizle();
                foreach (var nokta in indirilecek_cokgen_noktalari)
                {
                    Ayar_Paneli.Listeye_Koordinat_Ekle(nokta);
                }

                // 5. Çizimi ve boyutu güncelle
                Cokgen_Ciz();
                Indirme_Boyut_Hesapla_ve_Goster();
            }
            // Eğer geçmiş boşsa ama listede hala bir şeyler varsa 
            else if (radio_Cokgen.IsChecked == true && indirilecek_cokgen_noktalari.Count > 0)
            {
                indirilecek_cokgen_noktalari.RemoveAt(indirilecek_cokgen_noktalari.Count - 1);
            }
        }

        
        private void Geri_Al_Hafizasini_Guncelle(PointLatLng eski_konum, PointLatLng yeni_konum)
        {
            if (ekleme_gecmisi.Count == 0) return;

            // 1. Yığını diziye dök (En üstteki eleman 0. indiste olur)
            var gecmis_dizi = ekleme_gecmisi.ToArray();
            bool guncellendi = false;

            // 2. Dizide eski konumu bul ve yenisiyle değiştir
            for (int i = 0; i < gecmis_dizi.Length; i++)
            {
                // GMap PointLatLng karşılaştırması
                if (gecmis_dizi[i].Lat == eski_konum.Lat && gecmis_dizi[i].Lng == eski_konum.Lng)
                {
                    gecmis_dizi[i] = yeni_konum;
                    guncellendi = true;
                    break; // Sadece ilgili olanı değiştir (veya en son ekleneni)
                }
            }

            // 3. Eğer değişiklik yaptıysak yığını yeniden oluştur
            if (guncellendi)
            {
                ekleme_gecmisi.Clear();
                // Dizi: [Son, Orta, İlk] şeklinde gelir. Stacke geri koyarken sondan başa doğru (İlk -> Orta -> Son) koymalıyız ki sıra bozulmasın
                for (int i = gecmis_dizi.Length - 1; i >= 0; i--)
                {
                    ekleme_gecmisi.Push(gecmis_dizi[i]);
                }
            }
        }

        // 3. Mouse Tuşu Bırakıldığında
        private void Harita_Tiklanma_Birakildi(object sender, MouseButtonEventArgs e)
        {
           
            //if (indirme_var_mi) 
            //    return;

            // --- SÜRÜKLEME BİTİR ---
            if (e.ChangedButton == MouseButton.Middle)
            {
                surukleniyor_mu = false;
                Ana_Harita.ReleaseMouseCapture(); // Kilidi kaldır
                return;
            }

            // --- ÇİZİM BİTİR ---
            if (!indirme_var_mi && ciziliyor_mu && radio_Dikdortgen.IsChecked == true)
            {
                ciziliyor_mu = false;

                Point p = e.GetPosition(Ana_Harita);
                PointLatLng birakilan_nokta_latlng = Ana_Harita.FromLocalToLatLng((int)p.X, (int)p.Y);

                double latFark = Math.Abs(ilk_tiklanan_nokta_latlng.Lat - birakilan_nokta_latlng.Lat);
                double lngFark = Math.Abs(ilk_tiklanan_nokta_latlng.Lng - birakilan_nokta_latlng.Lng);

                if (latFark < 0.00001 && lngFark < 0.00001)
                {
                    Cizim_Temizle(); // Varsa minik çizimi temizle
                    Ayar_Paneli.Listeyi_Temizle(); // Sağ paneli boş bırak
                    return; // işlemi kes, aşağıya (liste eklemeye) geçme.
                }

                double ust_lat  = Math.Max(ilk_tiklanan_nokta_latlng.Lat, birakilan_nokta_latlng.Lat);
                double alt_lat  = Math.Min(ilk_tiklanan_nokta_latlng.Lat, birakilan_nokta_latlng.Lat);

                double sol_lng  = Math.Min(ilk_tiklanan_nokta_latlng.Lng, birakilan_nokta_latlng.Lng);
                double sag_lng  = Math.Max(ilk_tiklanan_nokta_latlng.Lng, birakilan_nokta_latlng.Lng);

                indirilecek_dikdortgen_noktalari.Clear();

                indirilecek_dikdortgen_noktalari.Add(new PointLatLng(ust_lat, sol_lng)); // sol üst *
                indirilecek_dikdortgen_noktalari.Add(new PointLatLng(ust_lat, sag_lng)); // sag üst
                indirilecek_dikdortgen_noktalari.Add(new PointLatLng(alt_lat, sag_lng)); // sag alt *
                indirilecek_dikdortgen_noktalari.Add(new PointLatLng(alt_lat, sol_lng)); // sol alt

                Ayar_Paneli.Listeyi_Temizle();

                //Ekrandaki koordinat listesine yazılacak koordinatlar
                Ayar_Paneli.Listeye_Koordinat_Ekle(new PointLatLng(ust_lat, sol_lng)); // sol üst 1
                Ayar_Paneli.Listeye_Koordinat_Ekle(new PointLatLng(ust_lat, sag_lng)); // sağ üst 2
                Ayar_Paneli.Listeye_Koordinat_Ekle(new PointLatLng(alt_lat, sag_lng)); // sağ alt 3
                Ayar_Paneli.Listeye_Koordinat_Ekle(new PointLatLng(alt_lat, sol_lng)); // sol alt 4

                // Çizim bitti, boyutu hesapla
                Indirme_Boyut_Hesapla_ve_Goster();
            }
        }

        // --- İNDİRME İŞLEMİ ---
        private void Harita_Indir(object sender, EventArgs e)
        {
            // 1. Kontrol: Nokta var mı
            if (indirilecek_cokgen_noktalari.Count < 3 && indirilecek_dikdortgen_noktalari.Count<4)
            {
                MessageBox.Show("Lütfen önce haritada bir alan oluşturun!");
                return;
            }

            // Çokgen kesişim kontrolü
            //if (radio_Cokgen.IsChecked == true && Kesisme_Kontrol_Et(indirilecek_dikdortgen_noktalari))
            //{
            //    MessageBox.Show("HATA: Çizdiğiniz alan hatalı! Çizgiler kesişiyor.", "Geometri Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            //    return;
            //}


            // --- ALAN SINIRLARINI HESAPLA ---
            double min_enlem = 90, max_enlem = -90, min_boylam = 180, max_boylam = -180;
            foreach (var nokta in indirilecek_cokgen_noktalari.Concat(indirilecek_dikdortgen_noktalari))
            {
                if (nokta.Lat < min_enlem) min_enlem = nokta.Lat;
                if (nokta.Lat > max_enlem) max_enlem = nokta.Lat;
                if (nokta.Lng < min_boylam) min_boylam = nokta.Lng;
                if (nokta.Lng > max_boylam) max_boylam = nokta.Lng;
            }

            // Zoom ve Provider Bilgisi
            int secili_zoom_seviyesi = Zoom_Secme_Paneli.SelectedZoomLevel;
            GMapProvider aktif_harita_saglayici = Ana_Harita.MapProvider;

            // --- TOPLAM PİKSEL GENİŞLİĞİ ---
            PointLatLng sol_ust_latlng = new PointLatLng(max_enlem, min_boylam);
            PointLatLng sag_alt_latlng = new PointLatLng(min_enlem, max_boylam);

            GPoint sol_ust_px = aktif_harita_saglayici.Projection.FromLatLngToPixel(sol_ust_latlng, secili_zoom_seviyesi);
            GPoint sag_alt_px = aktif_harita_saglayici.Projection.FromLatLngToPixel(sag_alt_latlng, secili_zoom_seviyesi);

            long genislik_px  = Math.Abs(sag_alt_px.X - sol_ust_px.X); // Boylamı temsil eder.  X ekseni Sağa doğru artar.
            long yukseklik_px = Math.Abs(sag_alt_px.Y - sol_ust_px.Y); // Enlemi temsil eder. Y ekseni Aşağı doğru artar.

            // --- BÖLME AYARLARI ---
            bool parcalara_bol_aktif_mi = Ayar_Paneli.IsSplitEnabled;

            int x_parca_sayisi = parcalara_bol_aktif_mi ? Ayar_Paneli.GetGridX() : 1;
            int y_parca_sayisi = parcalara_bol_aktif_mi ? Ayar_Paneli.GetGridY() : 1;

            // Bir parça en fazla kaç piksel olacak
            long parca_genislik_px  = genislik_px  / x_parca_sayisi;
            long parca_yukseklik_px = yukseklik_px / y_parca_sayisi;

            // JPG Sınırı: 20000*20000 piksel 
            // Eğer format JPG ise ve sınır aşılıyorsa uyarı 
            long parca_toplam_piksel = parca_genislik_px * parca_yukseklik_px;
            string secilen_uzanti = Ayar_Paneli.SelectedFileExtension; // .jpg veya .tif

            // Eğer kullanıcı JPG seçtiyse ama parça boyutu RAM limitini aşıyorsa
            if (secilen_uzanti == ".jpg" && parca_toplam_piksel > HaritaİndirmeServisi.MEMORY_LIMIT_PIXELS)
            {
                var result = MessageBox.Show(
                    $"UYARI: Seçilen alan çok büyük!\n\n" +
                    $"Parça Boyutu: {parca_genislik_px:N0} x {parca_yukseklik_px:N0} piksel\n" +
                    $"Güvenli Sınır: {Math.Sqrt(HaritaİndirmeServisi.MEMORY_LIMIT_PIXELS):N0} x {Math.Sqrt(HaritaİndirmeServisi.MEMORY_LIMIT_PIXELS):N0} piksel\n\n" +
                    $"Bu boyuttaki bir görüntü JPEG olarak işlenirken 'Yetersiz Bellek' hatası verebilir.\n" +
                    $"Bu yüzden sistem otomatik olarak 'TIFF' (BigTIFF) formatına geçiş yapacaktır.\n\n" +
                    $"Onaylıyor musunuz?",
                    "Otomatik Format Değişikliği",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                // Kullanıcı hayır derse işlemi iptal et
                if (result == MessageBoxResult.No)
                    return;

            }

            // --- 2. TİFF KONTROLÜ (RAM KORUMASI) ---
            // TIFF 4GB'a kadar destekler ama tek parçanın 200.000 pikseli geçmesi işlemciyi kasar
            if ((parca_genislik_px > 350000 || parca_yukseklik_px > 350000))
            {
                var result = MessageBox.Show($"UYARI: Parçalar çok büyük!\n" +
                                             $"Parça Başına: {parca_genislik_px} x {parca_yukseklik_px} piksel.\n\n" +
                                             $"Bu boyuttaki parçaları işlemek uzun sürebilir ve bilgisayarı yavaşlatabilir.\n" +
                                             $"Bölme sayısını artırmanız önerilir.\n\n" +
                                             $"Yine de devam edilsin mi?",
                                             "Büyük Parça Uyarısı", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (result == MessageBoxResult.No) 
                    return;
            }

            // --- 3. AŞIRI DOSYA SAYISI KONTROLÜ ---
            if (parcalara_bol_aktif_mi && (x_parca_sayisi > 150 || y_parca_sayisi > 150))
            {
                MessageBox.Show("Maksimum 150x150 parça sınırı var.", "Sınır", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // ---------------------------------------------
            
            int toplam_parca = x_parca_sayisi * y_parca_sayisi;

            // --- DOSYA KAYDETME PENCERESİ ---
            SaveFileDialog kaydetme_penceresi = new SaveFileDialog();
            string uzanti = Ayar_Paneli.SelectedFileExtension;

            kaydetme_penceresi.FileName = $"Harita";

            if (uzanti == ".tif")
            {
                kaydetme_penceresi.Filter = "TIFF Image|*.tif";
                kaydetme_penceresi.DefaultExt = ".tif";
            }
            else
            {
                kaydetme_penceresi.Filter = "JPEG Image|*.jpg";
                kaydetme_penceresi.DefaultExt = ".jpg";
            }

            kaydetme_penceresi.Title =  (toplam_parca > 1) ? $"Klasör ve Temel Dosya Adı Seçin ({toplam_parca} Parça İndirilecek)" : "Kaydedilecek Yeri Seçiniz";

            if (kaydetme_penceresi.ShowDialog() == false)
                return;

            string dosya_adi           = kaydetme_penceresi.FileName; // C:\Map\Harita.tif
            string dosya_yolu          = System.IO.Path.GetDirectoryName(dosya_adi);
            string uzantisiz_dosya_adi = System.IO.Path.GetFileNameWithoutExtension(dosya_adi);
            string dosya_uzantisi      = System.IO.Path.GetExtension(dosya_adi);

            //kilitleme ve başlatma
            _iptal_tokeni        = new CancellationTokenSource();
            _durdurma_eventi = new ManualResetEventSlim(true);

            // KİLİTLE
            indirme_var_mi = true;
            Ayar_Paneli.ArayuzuKilitle(true);
            Ayar_Paneli.İndirmeDurumunuAyarla(true);
            Hazir_Harita_Paneli.IsEnabled = false;
            Harita_Secim_Paneli.IsEnabled = false;
            PanelSelectionMode.IsEnabled  = false;
            Zoom_Secme_Paneli.IsEnabled = false; 

            // --- ASENKRON İŞLEM BAŞLAT ---
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    HaritaİndirmeServisi indirme_servisi = new HaritaİndirmeServisi();

                    // Toplam Genişlik ve Yükseklik (Derece cinsinden - Lat/Lng)
                    double enlem_farki  = max_enlem - min_enlem;
                    double boylam_farki = max_boylam - min_boylam;

                    // Her bir parçanın boyutu
                    double birim_parca_enlem_farki  = enlem_farki / y_parca_sayisi;
                    double birim_parca_boylam_farki = boylam_farki / x_parca_sayisi;

                    int parca_dosya_indexi = 0;

                    // --- GRID DÖNGÜSÜ ---
                    // Harita koordinatları yukarıdan aşağıya (MaxLat -> MinLat) azalır. Soldan sağa (MinLng -> MaxLng) artar.

                    for (int y = 0; y < y_parca_sayisi; y++)
                    {
                        for (int x = 0; x < x_parca_sayisi; x++)
                        {
                            parca_dosya_indexi++;
                            // Parçanın Koordinatlarını Hesapla
                            // Üst Sol (Start)
                            double parca_max_enlem  = max_enlem  - (y * birim_parca_enlem_farki);
                            double parca_min_enlem  = parca_max_enlem - birim_parca_enlem_farki;

                            double parca_min_boylam = min_boylam + (x * birim_parca_boylam_farki);
                            double parca_max_boylam = parca_min_boylam + birim_parca_boylam_farki;
               
                            PointLatLng parca_sol_ust_latlng = new PointLatLng(parca_max_enlem, parca_min_boylam);
                            PointLatLng parca_sag_alt_latlng = new PointLatLng(parca_min_enlem, parca_max_boylam);

                            // Dosya adını oluşturma
                            string parca_dosya_adi = "";

                           
                            if (toplam_parca > 1)
                                parca_dosya_adi = $"{uzantisiz_dosya_adi}{parca_dosya_indexi}{dosya_uzantisi}"; 
                            else
                                parca_dosya_adi = $"{uzantisiz_dosya_adi}{dosya_uzantisi}";

                            string tam_dosya_yolu = System.IO.Path.Combine(dosya_yolu, parca_dosya_adi);

                            // UI Güncelleme (Genel Durum)
                            this.Dispatcher.Invoke(() =>
                            {
                                Ayar_Paneli.Durum_Metni_Guncelle($"Parça {parca_dosya_indexi}/{toplam_parca} indiriliyor...");
                            });

                            // İlerleme Raporlayıcı 
                            var indirme_ilerleme_bildiricisi = new Progress<İndirme_İlerleme_Bilgisi>(info =>
                            {
                                // Arayüze paketi gönder
                                this.Dispatcher.Invoke(() => Ayar_Paneli.UpdateProgress(info));
                            });

                            // İSTEK OLUŞTUR
                            HaritaIndirmeIstegi parca_indirme_istegi = new HaritaIndirmeIstegi
                            {
                                Parca_Sol_Ust_latlng     = parca_sol_ust_latlng,
                                Parca_Sag_Alt_LatLng     = parca_sag_alt_latlng,
                                Zoom_Seviyesi            = secili_zoom_seviyesi,
                                Harita_Saglayici         = aktif_harita_saglayici,
                                Tam_Dosya_Yolu           = tam_dosya_yolu,
                                Indirme_Bildirici        = indirme_ilerleme_bildiricisi,
                                Iptal_Tokeni             = _iptal_tokeni.Token,
                                Durdurma_Eventi          = _durdurma_eventi
                            };

                            // İNDİR (Senkron çalışır- RAM için iyi)
                            indirme_servisi.Alani_Indir(parca_indirme_istegi);
                        }
                    }

                    // bitiş
                    this.Dispatcher.Invoke(async () =>
                    {
                        Ayar_Paneli.Durum_Metni_Guncelle("Tüm İşlemler Tamamlandı!");
                        await System.Threading.Tasks.Task.Delay(3000);
                        Ayar_Paneli.ResetProgress();
                        Ayar_Paneli.Durum_Metni_Guncelle("Sistem Hazır");
                        MessageBox.Show($"{toplam_parca} dosya başarıyla indirildi!\n\nKlasör: {dosya_yolu}", "Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);

                       // try { System.Diagnostics.Process.Start("explorer.exe", dosya_yolu); } catch { }          // INDIRILEN DOSYA YOLUNDAKİ KLASORU AÇAR
                    });
                }
                catch (Exception ex)
                {
                    // Hatanın iptal olup olmadığını kontrol et
                    bool isCancelled = ex is OperationCanceledException;

                    if (!isCancelled && ex is AggregateException agg)
                    {
                        agg.Flatten(); 
                        foreach (var inner in agg.InnerExceptions)
                        {
                            if (inner is OperationCanceledException)
                            {
                                isCancelled = true;
                                break;
                            }
                        }
                    }

                    if (!isCancelled && ex.Message.Contains("canceled") || ex.Message.Contains("iptal"))
                    {
                        isCancelled = true;
                    }

                    this.Dispatcher.Invoke(() =>
                    {
                        if (isCancelled)
                        {
                            // iptal durumu
                            Ayar_Paneli.Durum_Metni_Guncelle("İşlem İptal Edildi."); 
                            Ayar_Paneli.ResetProgress();                           
                        }
                        else
                        {
                            // gerçek hata durumu
                            MessageBox.Show("Hata: " + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                            Ayar_Paneli.Durum_Metni_Guncelle("Hata ile durdu.");
                        }
                    });
                }
                finally
                {
                    this.Dispatcher.Invoke(() =>
                    {
                        indirme_var_mi = false;
                        Ayar_Paneli.ArayuzuKilitle(false);
                        Ayar_Paneli.İndirmeDurumunuAyarla(false);

                        Hazir_Harita_Paneli.IsEnabled = true;
                        Harita_Secim_Paneli.IsEnabled = true;
                        PanelSelectionMode.IsEnabled = true;
                        Zoom_Secme_Paneli.IsEnabled = true; 

                        _iptal_tokeni?.Dispose();
                        _durdurma_eventi?.Dispose();
                    });
                }
            });
        }


        // Çokgen Çizimi
        private void Cokgen_Ciz()
        {
            if (indirilecek_cokgen_noktalari.Count < 2)
            {
                if (cokgen_alani != null) Ana_Harita.Markers.Remove(cokgen_alani);
                return;
            }

            if (cokgen_alani != null)
                Ana_Harita.Markers.Remove(cokgen_alani);

            // GMapPolygon nesnesi (Veri için)
            cokgen_alani = new GMapPolygon(indirilecek_cokgen_noktalari);

            // Görsel Şekil (Path)
            Path path = new Path();
            path.Stroke = Brushes.Lime; // Çerçeve
            path.StrokeThickness = 3;
            path.Fill = new SolidColorBrush(Color.FromArgb(120, 0, 0, 255));
            path.IsHitTestVisible = false;

            // --- DOLGU GARANTİSİ ---
            StreamGeometry streamGeom = new StreamGeometry();
            streamGeom.FillRule = FillRule.Nonzero;

            using (StreamGeometryContext ctx = streamGeom.Open())
            {
                GPoint gp0 = Ana_Harita.FromLatLngToLocal(indirilecek_cokgen_noktalari[0]);
                Point p0 = new Point(gp0.X, gp0.Y);

                ctx.BeginFigure(p0, isFilled: true, isClosed: true);

                for (int i = 1; i < indirilecek_cokgen_noktalari.Count; i++)
                {
                    GPoint gp = Ana_Harita.FromLatLngToLocal(indirilecek_cokgen_noktalari[i]);
                    Point p = new Point(gp.X, gp.Y);

                    ctx.LineTo(p, isStroked: true, isSmoothJoin: false);
                }
            }

            path.Data = streamGeom;
            // ---------------------------------

            cokgen_alani.Shape = path;
            Ana_Harita.Markers.Add(cokgen_alani);
        }


        //Dikdörtgen Çizimi
        private void Dikdortgen_Ciz(PointLatLng p1, PointLatLng p2)
        {
            if (dikdortgen_alani != null) 
                Ana_Harita.Markers.Remove(dikdortgen_alani);

            double ust_lat = Math.Max(p1.Lat, p2.Lat);
            double alt_lat = Math.Min(p1.Lat, p2.Lat);

            double sol_lng = Math.Min(p1.Lng, p2.Lng);
            double sag_lng = Math.Max(p1.Lng, p2.Lng);
         
            List<PointLatLng> dikdortgen_noktalari = new List<PointLatLng>();
            dikdortgen_noktalari.Add(new PointLatLng(ust_lat, sol_lng)); // sol üst 1
            dikdortgen_noktalari.Add(new PointLatLng(ust_lat, sag_lng)); // sağ üst 2
            dikdortgen_noktalari.Add(new PointLatLng(alt_lat, sag_lng)); // sağ alt 3
            dikdortgen_noktalari.Add(new PointLatLng(alt_lat, sol_lng)); // sol alt 4  

            dikdortgen_alani = new GMapPolygon(dikdortgen_noktalari);

            Path path = new Path();
            path.Stroke = Brushes.Red; path.StrokeThickness = 2;
            path.Fill = new SolidColorBrush(Color.FromArgb(50, 255, 0, 0));
            path.IsHitTestVisible = false;
            dikdortgen_alani.Shape = path;
            Ana_Harita.Markers.Add(dikdortgen_alani);
        }

        private void Hazir_Harita_Degistir(object sender, PointLatLng hedefKonum)
        {
            Ana_Harita.Position = hedefKonum;
            Ana_Harita.Zoom = 13;
        }

        private void Zoom_Gostergesi_Guncelle()
        {
            Ekranda_Zoom_Goster();
        }

        private void Ekranda_Zoom_Goster()
        {
            double zoom = Ana_Harita.Zoom;
            if (LblCurrentZoom != null)
            {
                LblCurrentZoom.Text = $"Zoom: {zoom:F1}x";
            }
        }

        private void SelectionMode_Changed(object sender, RoutedEventArgs e)
        {
            Cizim_Temizle();

            // Eğer Çokgen seçiliyse geri al butonu görünsün, değilse gizlensin
            if (radio_Cokgen.IsChecked == true)
            {
                Ayar_Paneli.GeriAlButonunuGoster(true);
            }
            else
            {
                Ayar_Paneli.GeriAlButonunuGoster(false);
            }

        }

        
        // İki çizginin kesişip kesişmediğini bulan matematik formülü
        private bool LinesIntersect(PointLatLng p1, PointLatLng p2, PointLatLng p3, PointLatLng p4)
        {
            double ccw(PointLatLng a, PointLatLng b, PointLatLng c)
            {
                return (b.Lng - a.Lng) * (c.Lat - a.Lat) - (b.Lat - a.Lat) * (c.Lng - a.Lng);
            }

            return ccw(p1, p3, p4) * ccw(p2, p3, p4) < 0 &&
                   ccw(p1, p2, p3) * ccw(p1, p2, p4) < 0;
        }

        // --- TEKERLEK KİLİDİ ---
        private void MainMap_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            //// Eğer indirme yapılıyorsa
            //if (indirme_var_mi)
            //{
            //    e.Handled = true;
            //}
        }

        private void Indirme_Boyut_Hesapla_ve_Goster()
        {
            // Eğer henüz seçim yoksa hesaplama
            if (indirilecek_cokgen_noktalari.Count < 3 && indirilecek_dikdortgen_noktalari.Count < 4)
            {
                Ayar_Paneli.Boyut_Bilgisi_Guncelle("Seçim Yok", false);
                Ayar_Paneli.Piksel_Bilgisi_Guncelle("-"); // Boşalt
                return;
            }

            // Seçili alanı bul
            double minLat = 90, maxLat = -90, minLng = 180, maxLng = -180;
            foreach (var p in indirilecek_cokgen_noktalari.Concat(indirilecek_dikdortgen_noktalari))
            {
                if (p.Lat < minLat) minLat = p.Lat;
                if (p.Lat > maxLat) maxLat = p.Lat;
                if (p.Lng < minLng) minLng = p.Lng;
                if (p.Lng > maxLng) maxLng = p.Lng;
            }

            PointLatLng sol_ust_latlng = new PointLatLng(maxLat, minLng); // sol üst
            PointLatLng sag_alt_latlng = new PointLatLng(minLat, maxLng); // sağ alt
            int secili_zoom_seviyesi = Zoom_Secme_Paneli.SelectedZoomLevel;

            //pixel gösterme için
            var provider = Ana_Harita.MapProvider;
            GPoint p1 = provider.Projection.FromLatLngToPixel(sol_ust_latlng, secili_zoom_seviyesi);
            GPoint p2 = provider.Projection.FromLatLngToPixel(sag_alt_latlng, secili_zoom_seviyesi);

            long genislik = Math.Abs(p2.X - p1.X);
            long yukseklik = Math.Abs(p2.Y - p1.Y);


            Ayar_Paneli.Piksel_Bilgisi_Guncelle($"{genislik:N0} x {yukseklik:N0} px");
            // ------------------------------------------



            // 1. BOYUT HESABI 
            var (min_byte, max_byte) = HaritaİndirmeServisi.Toplam_Boyut_Hesapla(sol_ust_latlng, sag_alt_latlng, secili_zoom_seviyesi, Ana_Harita.MapProvider);

            double minMb = min_byte / (1024.0 * 1024.0);
            double maxMb = max_byte / (1024.0 * 1024.0);

            double minGb = minMb / 1024.0;
            double maxGb = maxMb / 1024.0;

            // 2. KULLANICIYA BİLGİ VER
            string text;
            bool boyut_uyari = false;


            if (minGb >= 1.0 || maxGb >=1.0) 
            {
                text = $"~ {minGb:F2} - {maxGb:F2} GB";
                boyut_uyari = true; // orange-red 
            }
            else 
            {
                text = $"~ {minMb:F1} - {maxMb:F1} MB";
            }
           
            Ayar_Paneli.Boyut_Bilgisi_Guncelle(text, boyut_uyari);

            // 5. OTOMATİK KUTUCUK AÇMA
            double thresholdMB = 100.0; //sınır

            // Boyut 100 MB'dan büyükse
            if (minMb > thresholdMB)
            {
                // Otomatik tikle
                if (!Ayar_Paneli.IsSplitEnabled)
                {
                    Ayar_Paneli.Parcalara_Bol(true);
                }

                // durum metnini zorla güncelle
                Ayar_Paneli.Durum_Metni_Guncelle("UYARI: Boyut büyük! Parçalara bölünüyor.");
            }
            else
            {
                // Boyut küçükse ve indirme yoksa hazır de
                if (!indirme_var_mi)
                {
                    Ayar_Paneli.Durum_Metni_Guncelle("İndirmeye Hazır");
                }
            }
        }

        //EKLEME: EN AZ MALİYETLİ KENARIN ARASINA EKLE
        private void Noktayi_En_Uygun_Yere_Ekle(PointLatLng yeni_nokta)
        {
            // Eğer 3'ten az nokta varsa kenar yoktur, mecburen sona ekle
            if (indirilecek_cokgen_noktalari.Count < 3)
            {
                indirilecek_cokgen_noktalari.Add(yeni_nokta);
                return;
            }

            int en_iyi_index = -1;
            double en_az_mesafe_artisi = double.MaxValue;

            // Harita projeksiyonunu kullanarak gerçek mesafe hesabı 
            var projection = Ana_Harita.MapProvider.Projection;

            // Tüm kenarları tek tek kontrol et
            for (int i = 0; i < indirilecek_cokgen_noktalari.Count; i++)
            {
                // Mevcut Kenar: Nokta[i] -> Nokta[i+1]
                PointLatLng p1 = indirilecek_cokgen_noktalari[i];
                // Modulo (%) işlemi ile son noktayı ilk noktaya bağlayan kenarı da kontrol 
                PointLatLng p2 = indirilecek_cokgen_noktalari[(i + 1) % indirilecek_cokgen_noktalari.Count];

                // 1. Mevcut kenarın uzunluğu
                double eski_mesafe = projection.GetDistance(p1, p2);

                // 2. Eğer araya girersek oluşacak yeni yolun uzunluğu (P1 -> YENİ -> P2)
                double yeni_mesafe = projection.GetDistance(p1, yeni_nokta) +
                                     projection.GetDistance(yeni_nokta, p2);

                // 3. Bu hamle çevreyi ne kadar uzatıyor (Maliyet)
                double artis = yeni_mesafe - eski_mesafe;

                // En az artış sağlayan yeri seç
                if (artis < en_az_mesafe_artisi)
                {
                    en_az_mesafe_artisi = artis;
                    en_iyi_index = i;
                }
            }

            // En iyi bulunan kenarın arasına (index + 1) ekle
            indirilecek_cokgen_noktalari.Insert(en_iyi_index + 1, yeni_nokta);
        }

        // --- MATEMATİKSEL YARDIMCI: Bir noktanın bir doğru parçasına en yakın uzaklığı ---
        private double Noktanin_Dogruya_Uzakligi(System.Windows.Point p, System.Windows.Point p1, System.Windows.Point p2)
        {
            double x = p.X; double y = p.Y;
            double x1 = p1.X; double y1 = p1.Y;
            double x2 = p2.X; double y2 = p2.Y;

            double A = x - x1;
            double B = y - y1;
            double C = x2 - x1;
            double D = y2 - y1;

            double dot = A * C + B * D;
            double len_sq = C * C + D * D;
            double param = -1;
            if (len_sq != 0) // uzunluk 0 değilse
                param = dot / len_sq;

            double xx, yy;

            if (param < 0) { xx = x1; yy = y1; }
            else if (param > 1) { xx = x2; yy = y2; }
            else { xx = x1 + param * C; yy = y1 + param * D; }

            double dx = x - xx;
            double dy = y - yy;
            return Math.Sqrt(dx * dx + dy * dy);
        }


        private void MainWindow_Closed(object sender, EventArgs e)
        {
            try
            {
                // 1. İndirme varsa iptal et
                if (_iptal_tokeni != null && !_iptal_tokeni.IsCancellationRequested)
                {
                    _iptal_tokeni.Cancel(); 
                }

                // 2. Duraklatılmışsa serbest bırak 
                if (_durdurma_eventi != null)
                {
                    _durdurma_eventi.Set(); 
                }

                // 3. Harita kaynaklarını temizle
                if (Ana_Harita != null)
                {
                    Ana_Harita.Dispose();
                }
              
            }
            catch
            { }
            finally
            {
                Application.Current.Shutdown();
                Environment.Exit(0);
            }
        }
    }
}