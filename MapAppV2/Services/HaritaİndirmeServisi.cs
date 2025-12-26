using BitMiracle.LibTiff.Classic; // BigTIFF için
using GMap.NET;
using GMap.NET.Internals;
using GMap.NET.MapProviders;
using GMap.NET.WindowsPresentation;
using MapAppV2.Models;
using OSGeo.GDAL;
using OSGeo.OGR;
using OSGeo.OSR;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq.Expressions;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Media3D;
using GdalDriver = OSGeo.GDAL.Driver; // Belirsizliği çöz

namespace MapAppV2.Services
{
    public class HaritaİndirmeServisi
    {
        private const int max_zoom_seviyesi = 19;

        // RAM sınırı (piksel olarak). 20.000 x 20.000 = 400 Milyon Piksel (~1.5 GB RAM)
        // Bunun altındaysa HIZLI RAM modu, üstündeyse GÜVENLİ DISK modu çalışacak:
        public const long MEMORY_LIMIT_PIXELS = 20000 * 20000;

        // --- TURBO AYARLARI ---
        private const int PARALLEL_DOWNLOAD_LIMIT = 15; // Ban riskini artttır 20 istek. (15e arttırdım, yavaş çünkü)
        private const int MAX_RETRIES = 3; // Hata verirse 5 kere daha dene (3'e indirdim, 5 zaman kaybı)

        private long _processedCount = 0;
        private long _totalWork = 0;
        private int _lastReportedPercent = 0;


        private long _totalBytesDownloaded = 0; // Toplam inen bayt
        private System.Diagnostics.Stopwatch _speedWatch; // Hız kronometresi
        private long _lastReportTime = 0; // Son raporlama zamanı
        private long _lastReportBytes = 0; // Son raporlamadaki bayt


        public HaritaİndirmeServisi()
        {
            try
            {
                ServicePointManager.DefaultConnectionLimit = 1000; //bağlantı havuzunu genişlettim
                ServicePointManager.Expect100Continue = false;

                // Küçük paketlerin (resimlerin) birikmesini bekleme, hemen gönder
                ServicePointManager.UseNagleAlgorithm = false;
            }
            catch { }
        }

        private class TileTask { public int Zoom; public GPoint Coord; }

        public void Alani_Indir(HaritaIndirmeIstegi parca_indirme_istegi)
        {
            try
            {
                _processedCount = 0;
                _totalWork = 0;
                _lastReportedPercent = 0;
                _totalBytesDownloaded = 0;
                _lastReportBytes = 0;
                _lastReportTime = 0;
                _speedWatch = System.Diagnostics.Stopwatch.StartNew();

                int secili_zoom = parca_indirme_istegi.Zoom_Seviyesi;
                bool isHybrid = parca_indirme_istegi.Harita_Saglayici.DbId == GMapProviders.GoogleHybridMap.DbId;

                // Hedef katman sayısı tahmini
                int indirilecek_zoom_seviyesi = secili_zoom > max_zoom_seviyesi ? max_zoom_seviyesi : secili_zoom;

                GPoint parca_sol_ust_px = parca_indirme_istegi.Harita_Saglayici.Projection.FromLatLngToPixel(parca_indirme_istegi.Parca_Sol_Ust_latlng, indirilecek_zoom_seviyesi);
                GPoint parca_sag_alt_px = parca_indirme_istegi.Harita_Saglayici.Projection.FromLatLngToPixel(parca_indirme_istegi.Parca_Sag_Alt_LatLng, indirilecek_zoom_seviyesi);

                long sol_x_tile = parca_sol_ust_px.X / 256;  // X ekseni boylamı temsil eder ve sağa doğru artar. X ekseninde soldan Kaçıncı tile da olduğunu bildirir
                long sag_x_tile = parca_sag_alt_px.X / 256;  // X ekseni boylamı temsil eder ve sağa doğru artar. X ekseninde soldan Kaçıncı tile da olduğunu bildirir
                long ust_y_tile = parca_sol_ust_px.Y / 256;  // Y ekseni enlemi temsil eder ve aşağı doğru artar. Y ekseninde yukarıdan Kaçıncı tile da olduğunu bildirir
                long alt_y_tile = parca_sag_alt_px.Y / 256;  // Y ekseni enlemi temsil eder ve aşağı doğru artar. Y ekseninde yukarıdan Kaçıncı tile da olduğunu bildirir

                long tile_sayisi_x_ekseni = Math.Abs(sag_x_tile - sol_x_tile) + 1;  // mesela indirilecek parca x ekseninde 5 ve 7. tile larda bulunuyor ise 5,6,7 olmak üzere 3 tile vardır. O yüzden +1 ekledim.
                long tile_sayisi_y_ekseni = Math.Abs(alt_y_tile - ust_y_tile) + 1;

                long toplam_tile_sayisi = tile_sayisi_x_ekseni * tile_sayisi_y_ekseni;

                _totalWork += toplam_tile_sayisi; // indirme progress barı için iş yükü hesaplaması

                // Hedef indirme ve kaydetme
                DownloadTargetSmart(parca_sol_ust_px, parca_sag_alt_px, secili_zoom, parca_indirme_istegi);
            }

            catch (Exception ex)
            {
                if (ex is OperationCanceledException)
                {
                    throw;
                }

                // Eğer paralel işlemden gelen bir küme hatasıysa ve içinde iptal varsa
                if (ex is AggregateException agg)
                {
                    agg.Flatten(); // Hataları düzleştir
                    foreach (var inner in agg.InnerExceptions)
                    {
                        if (inner is OperationCanceledException)
                            throw new OperationCanceledException();
                    }
                }
                throw new Exception("İndirme Hatası: " + ex.Message);
            }
        }

        private void DownloadTargetSmart(GPoint parca_sol_ust_px, GPoint parca_sag_alt_px, int secili_zoom, HaritaIndirmeIstegi parca_indirme_istegi)
        {
            int indirilecek_zoom = secili_zoom;
            int olcek_katsayisi = 1;

            // Zoom seviyesi sınır kontrolü ve ölçekleme
            if (secili_zoom > max_zoom_seviyesi)
            {
                indirilecek_zoom = max_zoom_seviyesi;
                olcek_katsayisi = (int)Math.Pow(2, secili_zoom - max_zoom_seviyesi);
            }

            // Boyut hesaplamaları
            long parca_genislik_px = Math.Abs(parca_sag_alt_px.X - parca_sol_ust_px.X);
            long parca_yukseklik_px = Math.Abs(parca_sag_alt_px.Y - parca_sol_ust_px.Y);

            if (parca_genislik_px <= 0 || parca_yukseklik_px <= 0)
                throw new Exception("Alan hesaplanamadı.");

            long olceklenmis_genislik = parca_genislik_px * olcek_katsayisi;
            long olceklenmis_yukseklik = parca_yukseklik_px * olcek_katsayisi;

            long toplam_olceklenmis_pixel = olceklenmis_genislik * olceklenmis_yukseklik;

            // --- İNDİRME TÜRÜNE KARAR VERME ---

            // Kullanıcı zaten TIFF mi seçmiş
            bool isUserTiff = parca_indirme_istegi.Tam_Dosya_Yolu.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) ||
                              parca_indirme_istegi.Tam_Dosya_Yolu.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase);

            // Eğer kullanıcı TIFF seçtiyse veya boyut RAM limitini aşıyorsa GeoTIFF (BigTIFF) Modu
            if (isUserTiff || toplam_olceklenmis_pixel >= MEMORY_LIMIT_PIXELS)
            {
                string safePath = parca_indirme_istegi.Tam_Dosya_Yolu;

                //// Eğer boyut yüzünden buraya girdiysek ama dosya adı .jpg ise, .tif yapıyorum
                //if (!safePath.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) && !safePath.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase))
                //{
                //    safePath = Path.ChangeExtension(safePath, ".tif");
                //}

                // Düzeltilmiş yolu isteğe geri ata
                parca_indirme_istegi.Tam_Dosya_Yolu = safePath;

                // GeoTIFF indir (Koordinatlar dosya içine gömülür)
                BigTiff_Indir(parca_sol_ust_px, parca_sag_alt_px, indirilecek_zoom, olcek_katsayisi, parca_indirme_istegi);
            }
            else
            {
                // JPEG Modu

                // 1. Resmi indir ve kaydet
                Indir_ve_Kaydet(parca_sol_ust_px, parca_sag_alt_px, indirilecek_zoom, olcek_katsayisi, parca_indirme_istegi);

                // 2. Koordinat dosyalarını oluştur (.jgw ve .prj) JPEG içine koordinat gömemeyiz.
                PointLatLng gercek_sol_ust_latlng = parca_indirme_istegi.Harita_Saglayici.Projection.FromPixelToLatLng(parca_sol_ust_px, indirilecek_zoom);
                PointLatLng gercek_sag_alt_latlng = parca_indirme_istegi.Harita_Saglayici.Projection.FromPixelToLatLng(parca_sag_alt_px, indirilecek_zoom);

                Word_File_EPSG4326_Olustur(parca_indirme_istegi.Tam_Dosya_Yolu, parca_indirme_istegi.Parca_Sol_Ust_latlng, parca_indirme_istegi.Parca_Sag_Alt_LatLng, (int)olceklenmis_genislik, (int)olceklenmis_yukseklik);
            }

            // İlerleme bildirimi
            parca_indirme_istegi.Indirme_Bildirici?.Report(new İndirme_İlerleme_Bilgisi
            {
                Yuzde = 100,
                HizMetni = "Tamamlandı",
                IlerlemeMetni = $"{_totalWork} / {_totalWork}"
            });
        }

        private void Indir_ve_Kaydet(GPoint parca_sol_ust_px, GPoint parca_sag_alt_px, int indirilecek_zoom, int olcek_katsayisi, HaritaIndirmeIstegi parca_indirme_istegi)
        {

            long parca_genislik_px = Math.Abs(parca_sag_alt_px.X - parca_sol_ust_px.X);  // Boylamı temsil eder. X ekseni Sağa doğru artar.
            long parca_yukseklik_px = Math.Abs(parca_sag_alt_px.Y - parca_sol_ust_px.Y); // Enlemi temsil eder. Y ekseni Aşağı doğru artar.

            if (parca_genislik_px > int.MaxValue || parca_yukseklik_px > int.MaxValue)
            {
                throw new InvalidOperationException("parça pixel boyutları int sınırını aşıyor.");
            }

            long olceklenmis_genislik = parca_genislik_px * olcek_katsayisi;
            long olceklenmis_yukseklik = parca_yukseklik_px * olcek_katsayisi;

            GPoint sol_ust_tile = new GPoint(parca_sol_ust_px.X / 256, parca_sol_ust_px.Y / 256); // sol üst nokta kaçıncı tile'da onu belirtir
            GPoint sag_alt_tile = new GPoint(parca_sag_alt_px.X / 256, parca_sag_alt_px.Y / 256); // sag alt nokta kaçıncı tile'da onu belirtir

            List<GPoint> indirilecek_tiles = new List<GPoint>();


            // Tile indirilir

            // soldan sağa
            for (long x = sol_ust_tile.X; x <= sag_alt_tile.X; x++)
            {
                // yukarıdan aşağıya
                for (long y = sol_ust_tile.Y; y <= sag_alt_tile.Y; y++)
                {
                    indirilecek_tiles.Add(new GPoint(x, y));
                }
            }

            bool isHybrid = parca_indirme_istegi.Harita_Saglayici.DbId == GMapProviders.GoogleHybridMap.DbId;
            object syncLock = new object();

            using (Bitmap indirilecek_harita_tuvali = new Bitmap((int)parca_genislik_px, (int)parca_yukseklik_px))

            using (Graphics ressam = Graphics.FromImage(indirilecek_harita_tuvali)) // tuvali ressama bildiriyorum
            {
                //PARALEL İNDİRME
                Parallel.ForEach(indirilecek_tiles, new ParallelOptions { MaxDegreeOfParallelism = PARALLEL_DOWNLOAD_LIMIT, CancellationToken = parca_indirme_istegi.Iptal_Tokeni }, (indirilecek_tile) =>
                {
                    long tile_byte_size = 0; // 1. Bayt boyutu takibi için değişken

                    // Tekrar mekanizmalı indirme
                    PureImage indirilen_tile_gorseli = Tile_Indir(parca_indirme_istegi.Harita_Saglayici, indirilecek_tile, indirilecek_zoom, parca_indirme_istegi);

                    // Stitch - Birleştirme
                    if (indirilen_tile_gorseli != null)
                    {
                        // 2. Ana resmin boyutunu ekle (Data.Length stream uzunluğunu verir)
                        tile_byte_size += indirilen_tile_gorseli.Data.Length;

                        long xPos = (indirilecek_tile.X * 256) - parca_sol_ust_px.X;
                        long yPos = (indirilecek_tile.Y * 256) - parca_sol_ust_px.Y;

                        lock (syncLock)
                        {
                            using (var resim = Image.FromStream(indirilen_tile_gorseli.Data))
                            {
                                ressam.DrawImage(resim, xPos, yPos, 256, 256);
                            }
                        }

                        // Hybrid ise üzerine çiz
                        if (isHybrid)
                        {
                            var hibrit_resim = GMaps.Instance.GetImageFrom(GMapProviders.GoogleHybridMap, indirilecek_tile, indirilecek_zoom, out Exception ex);

                            if (hibrit_resim != null)
                            {
                                // 3. Hibrit katmanının boyutunu da ekle (Çünkü bu da internetten iniyor)
                                tile_byte_size += hibrit_resim.Data.Length;

                                lock (syncLock)
                                {
                                    using (var bh = Image.FromStream(hibrit_resim.Data))
                                    {
                                        ressam.DrawImage(bh, xPos, yPos, 256, 256);
                                    }
                                }
                            }
                        }
                    }

                    // 4. Güncellenmiş metodu çağır (artık 2 parametre alıyor)
                    Indirme_Barı_Guncelle(parca_indirme_istegi, tile_byte_size);
                });

                if (olcek_katsayisi > 1)
                {
                    using (Bitmap olceklenmis_harita_tuvali = new Bitmap((int)olceklenmis_genislik, (int)olceklenmis_yukseklik))
                    using (Graphics buyutucu_ressam = Graphics.FromImage(olceklenmis_harita_tuvali))
                    {
                        buyutucu_ressam.InterpolationMode = InterpolationMode.HighQualityBicubic;

                        buyutucu_ressam.DrawImage(indirilecek_harita_tuvali, 0, 0, olceklenmis_genislik, olceklenmis_yukseklik);  // eğer scale > 1 ise burayı bir kontrol et sorun yaşanıyorsa.

                        Resimi_Kaydet(olceklenmis_harita_tuvali, parca_indirme_istegi.Tam_Dosya_Yolu);
                    }
                }
                else
                {
                    Resimi_Kaydet(indirilecek_harita_tuvali, parca_indirme_istegi.Tam_Dosya_Yolu);
                }
            }

        }

        // Tek bir tile'i indirir (Hata olursa tekrar dener)
        private PureImage Tile_Indir(GMapProvider harita_saglayici, GPoint indirilecek_tile, int indirilecek_zoom, HaritaIndirmeIstegi parca_indirme_istegi)
        {
            parca_indirme_istegi.Iptal_Tokeni.ThrowIfCancellationRequested();
            parca_indirme_istegi.Durdurma_Eventi.Wait(parca_indirme_istegi.Iptal_Tokeni);

            bool isHybrid = harita_saglayici.DbId == GMapProviders.GoogleHybridMap.DbId;

            // Rastgelelik üretici (Sunucuyu şaşırtmak için)
            Random random = new Random();

            for (int i = 0; i < MAX_RETRIES; i++)
            {
                try
                {
                    //Thread.Sleep(random.Next(100, 500));
                    Thread.Sleep(random.Next(5, 25));
                    // -------------------------

                    PureImage sonuc = null;
                    Exception ex;

                    if (isHybrid)
                    {
                        var satellite = GMaps.Instance.GetImageFrom(GMapProviders.GoogleSatelliteMap, indirilecek_tile, indirilecek_zoom, out ex);

                        if (satellite != null)
                            sonuc = satellite;
                    }
                    else
                    {
                        sonuc = GMaps.Instance.GetImageFrom(harita_saglayici, indirilecek_tile, indirilecek_zoom, out ex);  // sunucudan image'i çeken kod. İndiren asıl kod.
                    }

                    if (sonuc != null)
                        return sonuc;

                    int baseDelay = 400; // ms, temel bekleme (ayarlanabilir)
                    int maxDelay = 5000; // 5 saniye max
                    int delay = Math.Min((baseDelay * (int)Math.Pow(2, i)), maxDelay);

                    Thread.Sleep(delay);

                    // Eğer başarısız olursa (sunucu cevap vermezse) bekleme süresini artır 
                    // Thread.Sleep(300 * (i + 1));
                }
                catch
                {
                    // Hata durumunda da biraz bekle
                    //Thread.Sleep(100);
                    int baseDelay = 500;
                    int delay = Math.Min((baseDelay * (int)Math.Pow(2, i)), 5000);
                    Thread.Sleep(delay);
                }
            }
            return null;
        }


        private void BigTiff_Indir(GPoint parca_sol_ust_px, GPoint parca_sag_alt_px, int indirilecek_zoom, int olcek_katsayisi, HaritaIndirmeIstegi bigtif_indirme_istegi)
        {
            // --- BOYUT HESAPLAMALARI ---
            int genislik_px = (int)(parca_sag_alt_px.X - parca_sol_ust_px.X);
            int yukseklik_px = (int)(parca_sag_alt_px.Y - parca_sol_ust_px.Y);

            int olcekli_genislik = genislik_px * olcek_katsayisi;
            int olcekli_yukseklik = yukseklik_px * olcek_katsayisi;

            // --- COĞRAFİ HESAPLAMALAR (GEOTIFF İÇİN) ---
            // Piksel noktalarını tekrar Lat/Lng'ye çeviriyorum tam köşe koordinatlarını bulmak için
            var projection = bigtif_indirme_istegi.Harita_Saglayici.Projection;
            PointLatLng sol_ust_latlng = projection.FromPixelToLatLng(parca_sol_ust_px, indirilecek_zoom);
            PointLatLng sag_alt_latlng = projection.FromPixelToLatLng(parca_sag_alt_px, indirilecek_zoom);

            // 1 pikselin kaç dereceye denk geldiğini hesapladım
            double pixelScaleX = Math.Abs(sag_alt_latlng.Lng - sol_ust_latlng.Lng) / olcekli_genislik;
            double pixelScaleY = Math.Abs(sol_ust_latlng.Lat - sag_alt_latlng.Lat) / olcekli_yukseklik;

            GPoint tile_sol_ust = new GPoint(parca_sol_ust_px.X / 256, parca_sol_ust_px.Y / 256);
            long tilesX = (parca_sag_alt_px.X / 256) - tile_sol_ust.X + 1;
            long tilesY = (parca_sag_alt_px.Y / 256) - tile_sol_ust.Y + 1;

            bool isHybrid = bigtif_indirme_istegi.Harita_Saglayici.DbId == GMapProviders.GoogleHybridMap.DbId;

            using (Tiff output = Tiff.Open(bigtif_indirme_istegi.Tam_Dosya_Yolu, "w"))
            {
                if (output == null)
                    throw new Exception("TIFF oluşturulamadı.");

                // --- STANDART TIFF AYARLARI ---
                output.SetField(TiffTag.IMAGEWIDTH, olcekli_genislik);
                output.SetField(TiffTag.IMAGELENGTH, olcekli_yukseklik);
                output.SetField(TiffTag.SAMPLESPERPIXEL, 3);
                output.SetField(TiffTag.BITSPERSAMPLE, 8);
                output.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
                output.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
                output.SetField(TiffTag.ROWSPERSTRIP, 1);
                output.SetField(TiffTag.COMPRESSION, Compression.LZW); // LZW Sıkıştırma

                // --- GEOTIFF ETİKETLERİ (EPSG:4326 - WGS84) ---

                // 1. ModelPixelScaleTag (33550) - Piksel boyutu
                double[] pixelScale = { pixelScaleX, pixelScaleY, 0.0 };
                output.SetField((TiffTag)33550, 3, pixelScale);

                // 2. ModelTiepointTag (33922) - Sol Üst Referans Noktası
                double[] tiePoints = { 0.0, 0.0, 0.0, sol_ust_latlng.Lng, sol_ust_latlng.Lat, 0.0 };
                output.SetField((TiffTag)33922, 6, tiePoints);

                // 3. GeoKeyDirectoryTag (34735)
                short[] geoKeys = {
                    1, 1, 0, 4,          // Header: Versiyon 1.1.0, 4 Anahtar (Key) var
                    1024, 0, 1, 2,       // GTModelTypeGeoKey: 2 (Geographic - Coğrafi)
                    1025, 0, 1, 1,       // GTRasterTypeGeoKey: 1 (RasterPixelIsArea - Piksel Alanı)
                    2048, 0, 1, 4326,    // GeographicTypeGeoKey: 4326 (WGS 84 - Tüm dünyada geçerli standart)
                    2054, 0, 1, 9102     // GeogAngularUnitsGeoKey: 9102 (Degree - Derece)
                };

                output.SetField((TiffTag)34735, geoKeys.Length, geoKeys);


                int bufferSize = 20;

                for (long y = 0; y < tilesY; y += bufferSize)
                {
                    bigtif_indirme_istegi.Iptal_Tokeni.ThrowIfCancellationRequested();
                    bigtif_indirme_istegi.Durdurma_Eventi.Wait(bigtif_indirme_istegi.Iptal_Tokeni);

                    List<GPoint> batchTiles = new List<GPoint>();
                    int actualBatchHeight = 0;
                    for (int k = 0; k < bufferSize; k++)
                    {
                        if (y + k >= tilesY) break;
                        actualBatchHeight++;
                        for (long x = 0; x < tilesX; x++) batchTiles.Add(new GPoint(tile_sol_ust.X + x, tile_sol_ust.Y + y + k));
                    }

                    ConcurrentDictionary<GPoint, Bitmap> downloadedCache = new ConcurrentDictionary<GPoint, Bitmap>();
                    Parallel.ForEach(batchTiles, new ParallelOptions { MaxDegreeOfParallelism = PARALLEL_DOWNLOAD_LIMIT, CancellationToken = bigtif_indirme_istegi.Iptal_Tokeni }, (tile) =>
                    {
                        long tile_byte_size = 0;
                        var indirilen_resim = Tile_Indir(bigtif_indirme_istegi.Harita_Saglayici, tile, indirilecek_zoom, bigtif_indirme_istegi);
                        if (indirilen_resim != null)
                        {
                            try
                            {
                                tile_byte_size += indirilen_resim.Data.Length;
                                Bitmap bmp = new Bitmap(indirilen_resim.Data);
                                if (isHybrid)
                                {
                                    var h_img = GMaps.Instance.GetImageFrom(GMapProviders.GoogleHybridMap, tile, indirilecek_zoom, out Exception ex);
                                    if (h_img != null)
                                    {
                                        tile_byte_size += h_img.Data.Length;
                                        using (var g = Graphics.FromImage(bmp))
                                        using (var hb = Image.FromStream(h_img.Data))
                                            g.DrawImage(hb, 0, 0);
                                    }
                                }
                                downloadedCache.TryAdd(tile, bmp);
                            }
                            catch { }
                        }
                        Indirme_Barı_Guncelle(bigtif_indirme_istegi, tile_byte_size);
                    });

                    for (int k = 0; k < actualBatchHeight; k++)
                    {
                        long currentTileY = y + k;
                        for (int rowInTile = 0; rowInTile < 256; rowInTile++)
                        {
                            long globalY = (currentTileY * 256) + rowInTile;
                            long pixelY = (tile_sol_ust.Y * 256) + globalY;
                            if (pixelY < parca_sol_ust_px.Y || pixelY >= parca_sag_alt_px.Y) continue;

                            byte[] scanline = new byte[olcekli_genislik * 3];
                            for (long x = 0; x < tilesX; x++)
                            {
                                GPoint currentTile = new GPoint(tile_sol_ust.X + x, tile_sol_ust.Y + y + k);
                                if (downloadedCache.TryGetValue(currentTile, out Bitmap bmp))
                                {
                                    for (int s = 0; s < olcek_katsayisi; s++)
                                    {
                                        for (int colInTile = 0; colInTile < 256; colInTile++)
                                        {
                                            long pixelX = (tile_sol_ust.X * 256) + (x * 256) + colInTile;
                                            if (pixelX < parca_sol_ust_px.X || pixelX >= parca_sag_alt_px.X) continue;
                                            long targetX = (pixelX - parca_sol_ust_px.X) * olcek_katsayisi + s;
                                            if (targetX >= olcekli_genislik) break;
                                            Color c = bmp.GetPixel(colInTile, rowInTile);
                                            int idx = (int)targetX * 3;
                                            scanline[idx] = c.R; scanline[idx + 1] = c.G; scanline[idx + 2] = c.B;
                                        }
                                    }
                                }
                            }
                            for (int s = 0; s < olcek_katsayisi; s++) output.WriteScanline(scanline, (int)((globalY - (parca_sol_ust_px.Y % 256)) * olcek_katsayisi + s));
                        }
                    }
                    foreach (var bmp in downloadedCache.Values) bmp.Dispose();
                    downloadedCache.Clear();
                }
            }
        }

        // --- WORLD FILE OLUŞTURUCU --- .jgw (JPEG için) veya .tfw (TIFF için) oluşturur
        private void Word_File_EPSG4326_Olustur(string imagePath, PointLatLng sol_ust, PointLatLng sag_alt, int olceklenmis_genislik, int olceklenmis_yukseklik)
        {
            try
            {
                string ext = Path.GetExtension(imagePath).ToLower();
                // DÜZELTME: Uzantı kontrolü
                string worldExt = (ext == ".tif" || ext == ".tiff") ? ".tfw" : ".jgw";
                string worldPath = Path.ChangeExtension(imagePath, worldExt);

                double pixelScaleX = (sag_alt.Lng - sol_ust.Lng) / olceklenmis_genislik;
                double pixelScaleY = (sag_alt.Lat - sol_ust.Lat) / olceklenmis_yukseklik;

                using (StreamWriter writer = new StreamWriter(worldPath))
                {
                    writer.WriteLine(pixelScaleX.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    writer.WriteLine("0");
                    writer.WriteLine("0");
                    writer.WriteLine(pixelScaleY.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    writer.WriteLine(sol_ust.Lng.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    writer.WriteLine(sol_ust.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                string prjPath = Path.ChangeExtension(imagePath, ".prj");
                File.WriteAllText(prjPath,
                    "GEOGCS[\"WGS 84\"," +
                    "\nDATUM[\"WGS_1984\"," +
                    "\nSPHEROID[\"WGS 84\",6378137,298.257223563," +
                    "\nAUTHORITY[\"EPSG\",\"7030\"]]," +
                    "\nAUTHORITY[\"EPSG\",\"6326\"]]," +
                    "\nPRIMEM[\"Greenwich\",0," +
                    "\nAUTHORITY[\"EPSG\",\"8901\"]]," +
                    "\nUNIT[\"degree\",0.0174532925199433," +
                    "\nAUTHORITY[\"EPSG\",\"9122\"]]," +
                    "\nAUTHORITY[\"EPSG\",\"4326\"]],");
            }

            catch (Exception ex) { Console.WriteLine("World File Hatası: " + ex.Message); }
        }




        private void Indirme_Barı_Guncelle(HaritaIndirmeIstegi request, long indirilen_byte_boyutu)
        {
            long currentCount = Interlocked.Increment(ref _processedCount);
            long totalBytes = Interlocked.Add(ref _totalBytesDownloaded, indirilen_byte_boyutu);

            long currentTime = _speedWatch.ElapsedMilliseconds;

            // 250 ms'de bir güncelle (Saniyede 4 kare)
            if (currentTime - _lastReportTime > 250 || currentCount == _totalWork)
            {
                lock (_speedWatch) // Thread çakışmasını önle
                {
                    if (currentTime - _lastReportTime > 250 || currentCount == _totalWork)
                    {
                        // Hız hesabı (Byte / Saniye)
                        double timeDiffSec = (currentTime - _lastReportTime) / 1000.0;
                        long byteDiff = totalBytes - _lastReportBytes;

                        double speed = 0;
                        if (timeDiffSec > 0) speed = byteDiff / timeDiffSec;

                        // Formatla (MB/s veya KB/s)
                        string speedText = "";
                        if (speed > 1024 * 1024) speedText = $"{speed / (1024 * 1024):F2} MB/s";
                        else speedText = $"{speed / 1024:F0} KB/s";

                        // Yüzde hesabı (Ondalıklı)
                        double percent = 0;
                        if (_totalWork > 0) percent = (double)currentCount / _totalWork * 100.0;

                        // Bilgi paketi oluştur
                        var info = new İndirme_İlerleme_Bilgisi
                        {
                            Yuzde = percent,
                            HizMetni = speedText,
                            IlerlemeMetni = $"{currentCount} / {_totalWork}"
                        };

                        // Raporla
                        request.Indirme_Bildirici?.Report(info);

                        // Değerleri güncelle
                        _lastReportTime = currentTime;
                        _lastReportBytes = totalBytes;
                    }
                }
            }
        }

        private void Resimi_Kaydet(Bitmap image, string path)
        {
            if (path.EndsWith(".tif") || path.EndsWith(".tiff"))
            {
                image.Save(path, ImageFormat.Tiff);
            }
            else
            {
                image.Save(path, ImageFormat.Jpeg);
            }
        }



        // Dosya boyutunu(Byte) tahmin eder
        public static (long min, long max) Toplam_Boyut_Hesapla(PointLatLng sol_ust_latlng, PointLatLng sag_alt_latlng, int secili_zoom_seviyesi, GMapProvider provider)
        {
            try
            {
                GPoint sol_ust_pixel = provider.Projection.FromLatLngToPixel(sol_ust_latlng, secili_zoom_seviyesi);
                GPoint sag_alt_pixel = provider.Projection.FromLatLngToPixel(sag_alt_latlng, secili_zoom_seviyesi);

                long genislik_px = Math.Abs(sag_alt_pixel.X - sol_ust_pixel.X);
                long yukseklik_px = Math.Abs(sag_alt_pixel.Y - sol_ust_pixel.Y);


                long rawBytes = genislik_px * yukseklik_px * 3; // (Toplam Pixel * Kanal * Byte)   // RGB TIF 3 kanal 8 bit yani 1 byte



                long min_tahmin = rawBytes * 30 / 100; // iyi sıkışma
                long max_tahmin = rawBytes * 70 / 100; // kötü sıkışma


                return (min_tahmin, max_tahmin);
            }
            catch
            {
                return (0, 0);
            }
        }

        // --- WEB MERCATOR DÖNÜŞÜMÜ (Google Maps Standardı) ---
        private void LatLonToWebMercator(double lat, double lon, out double x, out double y)
        {
            const double EarthRadius = 6378137.0;
            x = (lon * Math.PI / 180.0) * EarthRadius;
            double sinLat = Math.Sin(lat * Math.PI / 180.0);
            y = (EarthRadius / 2.0) * Math.Log((1.0 + sinLat) / (1.0 - sinLat));
        }



        const double EarthRadius = 6378137.0;
        const double OriginShift = Math.PI * EarthRadius;


        public static (double X, double Y) LatLonToMeters(double lat, double lon)
        {
            double x = lon * OriginShift / 180.0;
            double y = Math.Log(Math.Tan((90 + lat) * Math.PI / 360.0)) / (Math.PI / 180.0);
            y = y * OriginShift / 180.0;

            return (x, y);
        }
    }
}