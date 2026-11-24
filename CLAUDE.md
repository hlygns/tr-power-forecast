# Türkiye Elektrik Tüketimi Tahmin Platformu

> Repo adı: `tr-power-forecast`
> Bu dosya Claude Code için proje rehberidir. Her oturumda önce bunu oku.

---

## 1. Proje Ne Yapıyor?

Türkiye'nin **ertesi günkü saatlik elektrik tüketimini** (24 saat, MWh) tahmin eden bir sistem.

- Python tarafı geçmiş tüketim, hava durumu ve tatil verisiyle bir tahmin modeli eğitir ve servis eder.
- .NET tarafı her gün otomatik olarak yeni veriyi çeker, tahmin ister, sonuçları veritabanına kaydeder.
- Ertesi gün gerçekleşen tüketim gelince tahminle karşılaştırılır ve modelin başarısı ölçülür.
- React dashboard'da yarının tahmini, geçmiş tahmin ve gerçek değer karşılaştırması ve analizler gösterilir.

**Amaç:** Portföy projesi. Hem veri/ML becerisini (zaman serisi tahmini) hem de backend becerisini (.NET, mikroservis, zamanlanmış işler) aynı projede göstermek.

---

## 2. Teknolojiler

| Katman | Teknoloji |
|---|---|
| ML servisi | Python 3.13, pandas, scikit-learn, LightGBM, FastAPI, Jupyter |
| Backend | ASP.NET Core Web API (.NET 10 LTS), Clean Architecture, EF Core |
| Zamanlanmış işler | Hangfire |
| Veritabanı | PostgreSQL (Docker içinde) |
| Frontend | React + Vite + TypeScript, Recharts |
| Altyapı | Docker Compose, GitHub Actions (CI) |
| Test | xUnit (+ Moq) .NET için, pytest Python için |

---

## 3. Veri Kaynakları

1. **Elektrik tüketimi:** EPİAŞ Şeffaflık Platformu API (v2)
   - Saatlik gerçekleşen tüketim verisi, en az son 3–4 yıl.
   - API kimlik doğrulaması için ücretsiz hesap ve TGT token gerekiyor. Endpoint'leri ve auth akışını **resmi dokümantasyondan doğrula**, tahmin etme.
   - Kullanıcı adı ve şifre `.env` dosyasında tutulacak. `.env` asla commit edilmeyecek.
2. **Hava durumu:** Open-Meteo (ücretsiz, API key gerekmiyor)
   - Geçmiş saatlik sıcaklık için Historical API, yarının sıcaklığı için Forecast API.
   - Şehirler: İstanbul, Ankara, İzmir, Bursa, Antalya. Ülke geneli için nüfus ağırlıklı ortalama sıcaklık hesaplanacak.
3. **Tatiller:** Python `holidays` kütüphanesi (Türkiye). Resmî tatiller, Ramazan ve Kurban Bayramı, arife günleri.

---

## 4. Mimari

```
          ┌──────────────┐
          │ React (web/) │
          └──────┬───────┘
                 │ HTTP
          ┌──────▼──────────────┐         ┌───────────────────┐
          │ ASP.NET Core API    │  HTTP   │ FastAPI           │
          │ (api/)              ├────────►│ (ml-service/)     │
          │ + Hangfire job'ları │         │ /predict          │
          └──────┬───────┬──────┘         └───────────────────┘
                 │       │
       ┌─────────▼─┐   ┌─▼─────────────────────┐
       │PostgreSQL │   │ EPİAŞ API, Open-Meteo │
       └───────────┘   └───────────────────────┘
```

**Günlük akış (Hangfire job, her gün belirli bir saatte):**
1. EPİAŞ'tan dünün gerçekleşen tüketimini çek ve kaydet.
2. Dünün tahminini gerçekleşen değerle karşılaştır, hata metriğini (MAPE) kaydet.
3. Open-Meteo'dan yarının hava tahminini çek.
4. FastAPI `/predict` endpoint'ine gerekli verileri gönder, yarının 24 saatlik tahminini al.
5. Tahmini, hangi model versiyonuyla yapıldığı bilgisiyle birlikte kaydet.

**Kural:** Modelin eğitimi API'de değil, `ml-service/training/` altındaki script'lerle **offline** yapılır. Eğitilen model dosyası versiyon numarasıyla kaydedilir, FastAPI bu dosyayı yükler.

---

## 5. Klasör Yapısı

```
tr-power-forecast/
├── CLAUDE.md
├── README.md
├── docker-compose.yml
├── .env.example
├── .github/workflows/ci.yml
│
├── ml-service/
│   ├── notebooks/
│   │   ├── 01_veri_kesfi.ipynb
│   │   ├── 02_baseline.ipynb
│   │   └── 03_lightgbm.ipynb
│   ├── src/
│   │   ├── data/          # EPİAŞ, Open-Meteo veri çekme
│   │   ├── features/      # feature engineering
│   │   └── models/        # model yükleme ve tahmin
│   ├── training/
│   │   └── train.py       # modeli eğitir, models/ altına versiyonlu kaydeder
│   ├── app/
│   │   └── main.py        # FastAPI
│   ├── models/            # kayıtlı model dosyaları (git'e eklenmez)
│   ├── tests/
│   ├── requirements.txt
│   └── Dockerfile
│
├── api/
│   ├── src/
│   │   ├── PowerForecast.Domain/
│   │   ├── PowerForecast.Application/
│   │   ├── PowerForecast.Infrastructure/   # EF Core, EPİAŞ client, ML client, Hangfire
│   │   └── PowerForecast.WebApi/
│   ├── tests/
│   │   └── PowerForecast.UnitTests/
│   └── Dockerfile
│
└── web/
    ├── src/
    └── Dockerfile
```

---

## 6. Makine Öğrenmesi Kısmı

### 6.1 Problem tanımı
- **Hedef:** Yarının 24 saatinin her biri için tüketim (MWh).
- **Tahmin anı:** Bugün öğleden sonra. Bu yüzden en yeni bilinen veri bugünün birkaç saat öncesine kadar olan tüketim.

### 6.2 ⚠️ Veri sızıntısı (data leakage) kuralları — ÇOK ÖNEMLİ
- Train/test ayrımı **zamana göre** yapılır, asla rastgele karıştırılmaz (shuffle yok).
  - Örnek: 2022–2024 train, 2025'in ilk yarısı validation, sonrası test.
- Lag feature'lar tahmin anında gerçekten bilinen değerlerden oluşmalı. Yarının saat 15'i için "1 saat önceki tüketim" bilinemez. **Güvenli lag'ler: 48 saat ve 168 saat (1 hafta) öncesi.**
- Sıcaklık feature'ı: Eğitimde gerçekleşen sıcaklık, canlı tahminde hava tahmini kullanılır. Bu fark README'de dürüstçe not edilecek.

### 6.3 Feature'lar
- Takvim: saat, haftanın günü, ay, hafta sonu mu, yılın günü
- Tatil: resmî tatil mi, bayram mı, arife mi, bayram köprüsü mü
- Hava: nüfus ağırlıklı sıcaklık, ısıtma ve soğutma etkisi (örneğin 18°C altı ve 24°C üstü sapma)
- Lag: 48 ve 168 saat önceki tüketim, son 7 günün aynı saat ortalaması

### 6.4 Model sırası (karşılaştırmalı ilerlenecek)
1. **Naive baseline:** dünün aynı saati
2. **Seasonal naive:** geçen haftanın aynı günü ve saati
3. **LightGBM:** yukarıdaki feature'larla
4. *(İsteğe bağlı)* LightGBM quantile regression ile güven aralığı (alt ve üst sınır)

### 6.5 Metrikler
- **MAPE** (ana metrik), MAE, RMSE
- Sonuçlar README'de tablo olarak verilecek: Model | MAPE | MAE | RMSE
- Ayrıca: bayram günlerinde ve normal günlerde hata ayrı ayrı raporlanacak.

### 6.6 FastAPI endpoint'leri
- `POST /predict` → girdi: tarih + saatlik sıcaklık tahmini + gerekli lag değerleri; çıktı: 24 saatlik tahmin + model versiyonu
- `GET /health`
- `GET /model-info` → model versiyonu, eğitim tarihi, test metrikleri

---

## 7. Backend (.NET) Kısmı

### 7.1 Veritabanı tabloları
- `HourlyConsumption` — Timestamp (UTC), ConsumptionMwh
- `HourlyWeather` — Timestamp, City, TemperatureC, IsForecast
- `Forecast` — TargetTimestamp, PredictedMwh, LowerMwh?, UpperMwh?, ModelVersion, CreatedAt
- `DailyAccuracy` — Date, Mape, Mae, ModelVersion
- `JobRun` — JobName, StartedAt, FinishedAt, Status, ErrorMessage

### 7.2 API endpoint'leri
- `GET /api/consumption?from=&to=` — gerçekleşen tüketim
- `GET /api/forecasts/next-day` — yarının 24 saatlik tahmini
- `GET /api/forecasts/compare?from=&to=` — tahmin ve gerçek değer yan yana
- `GET /api/accuracy?from=&to=` — günlük MAPE trendi
- `GET /api/model-info` — ML servisinden model bilgisini aktarır
- `POST /api/jobs/daily-run` — günlük job'ı elle tetikler (geliştirme ve demo için)

### 7.3 Kurallar
- Clean Architecture: Domain, Application, Infrastructure, WebApi katmanları
- Dış servis çağrıları (EPİAŞ, Open-Meteo, ML servisi) interface arkasında tutulacak, böylece testte mock'lanabilecek.
- HttpClient için `IHttpClientFactory` ve retry politikası (Polly veya .NET resilience) kullanılacak.
- Tüm zamanlar veritabanında UTC tutulacak, ekranda Türkiye saatine (UTC+3) çevrilecek.
- Hangfire dashboard sadece geliştirme ortamında açık olacak.

---

## 8. Dashboard (React)

1. **Yarının tahmini:** 24 saatlik çizgi grafik, varsa güven aralığı bandıyla
2. **Tahmin ve gerçek:** son 7 veya 30 gün, iki çizgi üst üste
3. **Model başarısı:** günlük MAPE trendi ve ortalama MAPE kartı
4. **Analizler:**
   - Sıcaklık ve tüketim ilişkisi (scatter grafik)
   - Bayram ve normal gün tüketim karşılaştırması
   - Haftanın günlerine ve saatlere göre tüketim ısı haritası

---

## 9. Yol Haritası (sırayla, adım adım)

### Faz 0 — Kurulum
- [x] Repo ve klasör yapısı, `.gitignore`, `.env.example`
- [x] EPİAŞ hesabı ve API'ye bağlantı testi
- [x] Python sanal ortamı ve `requirements.txt`

### Faz 1 — Veri ve keşif (notebook)
- [ ] EPİAŞ'tan 3–4 yıllık saatlik tüketimi çek ve CSV/Parquet olarak kaydet
- [ ] Open-Meteo'dan aynı dönemin şehir sıcaklıklarını çek
- [ ] Eksik ve aykırı değer kontrolü
- [ ] Grafikler: günlük ve haftalık desen, mevsimsellik, bayram etkisi, sıcaklık ilişkisi

### Faz 2 — Model (notebook → script)
- [ ] Naive ve seasonal naive baseline, metrikler
- [ ] Feature engineering
- [ ] LightGBM eğitimi ve baseline'larla karşılaştırma tablosu
- [ ] Feature importance grafiği
- [ ] `training/train.py` ile versiyonlu model kaydı

### Faz 3 — ML servisi
- [ ] FastAPI: `/predict`, `/health`, `/model-info`
- [ ] pytest testleri
- [ ] Dockerfile

### Faz 4 — .NET backend
- [ ] Clean Architecture iskeleti, EF Core ve PostgreSQL, migration'lar
- [ ] EPİAŞ, Open-Meteo ve ML servisi client'ları (interface + implementasyon)
- [ ] Hangfire günlük job'ı (bölüm 4'teki akış)
- [ ] Geçmiş verinin veritabanına ilk yüklemesi (seed / backfill)
- [ ] API endpoint'leri ve xUnit testleri

### Faz 5 — Dashboard
- [ ] React + Vite + TypeScript kurulumu
- [ ] Bölüm 8'deki 4 ekran

### Faz 6 — Vitrin
- [ ] `docker compose up` ile tüm sistemin tek komutla çalışması
- [ ] GitHub Actions: build ve test
- [ ] README (bölüm 10)
- [ ] Demo GIF'i

---

## 10. README'de Olması Gerekenler
- Problem ve neden önemli olduğu (1 paragraf)
- Mimari diyagramı
- Veri kaynakları
- Model karşılaştırma tablosu (gerçek sayılarla)
- Ekran görüntüleri ve demo GIF'i
- Nasıl çalıştırılır (`docker compose up`)
- Sınırlamalar (örneğin eğitimde gerçek sıcaklık, canlıda tahmin sıcaklığı kullanılması)

---

## 11. Claude İçin Çalışma Kuralları
- Ben (Hülya) kodu okuyup kontrol ederek öğreniyorum. **Her adımı küçük tut**, bir seferde tek bir faz maddesi üzerinde çalış.
- Yazdığın her önemli kod parçasından sonra **ne yaptığını ve neden öyle yaptığını Türkçe olarak kısaca açıkla**.
- Önemli bir karar varsa (kütüphane seçimi, mimari değişiklik) önce bana sor.
- Dış API'lerin endpoint ve parametrelerini uydurma. Emin değilsen dokümantasyonu kontrol et veya bana söyle.
- Kod, değişken isimleri ve commit mesajları **İngilizce**, açıklamalar **Türkçe** olsun.
- Bir madde bitince bu dosyadaki checkbox'ı `[x]` yap.
- Gizli bilgileri (şifre, token) asla koda yazma, `.env` kullan.
- `git push` yapma; commit/push komutlarını yaz, Hülya kendisi çalıştırır.

---

## 12. Mülakatta Anlatılacak Noktalar (proje bitince dolduracağım)
- Neden zamana göre train/test ayrımı yaptım? Veri sızıntısını nasıl önledim?
- Baseline'a göre ne kadar iyileştirme sağladım? (MAPE: ___ → ___)
- Bayram günlerinde model neden zorlanıyor, nasıl iyileştirdim?
- .NET ve Python servisleri nasıl haberleşiyor, biri çökerse ne oluyor?
- Hangfire job'ı başarısız olursa ne oluyor?
