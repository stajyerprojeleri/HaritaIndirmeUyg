using GMap.NET;
using GMap.NET.MapProviders;
using System;
using MapAppV2.Models;

namespace MapAppV2.Models
{
    public class HaritaIndirmeIstegi
    {
        public PointLatLng Parca_Sol_Ust_latlng { get; set; }
        public PointLatLng Parca_Sag_Alt_LatLng { get; set; }
        public int Zoom_Seviyesi { get; set; }
        public GMapProvider Harita_Saglayici { get; set; }
        public string Tam_Dosya_Yolu { get; set; }
        public IProgress<İndirme_İlerleme_Bilgisi> Indirme_Bildirici { get; set; }
        public CancellationToken Iptal_Tokeni { get; set; }
        public ManualResetEventSlim Durdurma_Eventi { get; set; }   
    }
} 