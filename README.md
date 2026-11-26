# Türkiye Elektrik Tüketimi Tahmini

Türkiye'nin **ertesi günkü saatlik elektrik tüketimini** (24 saat, MWh) tahmin eden uçtan uca bir sistem: veri toplama → SQL analizleri → makine öğrenmesi modeli → Python tahmin servisi → .NET backend ve zamanlanmış günlük job → Power BI dashboard.

Elektrik depolanamadığı için üretim her an tüketime eşit olmak zorunda. Şebeke işletmecisi ve üreticiler hangi santrali ne zaman devreye alacaklarını ertesi günün tüketim tahminine göre planlıyor. Tahmin hatası ya pahalı yedek kapasiteye ya da dengesizlik maliyetine dönüşüyor. Bu projede Türkiye için bu tahmini yapan, her gün kendini otomatik güncelleyen ve başarısını ölçen bir sistem kuruldu.

---

## Sonuçlar

**Test dönemi** (Temmuz 2025 – Kasım 2026, modelin hiç görmediği 512 gün):

| Model | MAPE | MAE (MWh) | RMSE (MWh) |
|---|---|---|---|
| Naive — 2 gün önceki aynı saat | 7,70 % | 3.101 | 4.375 |
| Seasonal naive — geçen haftanın aynı saati | 4,65 % | 1.859 | 2.815 |
| Son 7 günün aynı saat ortalaması | 5,90 % | 2.330 | 3.273 |
| **LightGBM** | **2,07 %** | **865** | **1.143** |

En iyi basit yönteme göre hata **yarıdan fazla azaldı**. En büyük kazanç bayramlarda:

| Gün tipi (test) | Seasonal naive | LightGBM |
|---|---|---|
| Normal gün | 3,56 % | **1,95 %** |
| Bayram ve arife | 28,34 % | **4,34 %** |
| Bayramdan sonraki hafta | 16,16 % | **3,46 %** |
| Resmî tatil | 10,36 % | **2,92 %** |

![Kurban Bayramı 2026 tahmini](docs/images/forecast_kurban_bayrami_2026.png)
*Kurban Bayramı 2026: "geçen hafta" kuralı (turuncu) bayramda normal haftayı, bayramdan sonra ise bayramı kopyalıyor. LightGBM (mavi) iki geçişi de yakalıyor.*

## Veri analizinden bulgular

SQL ile yapılan keşif analizlerinden (`sql/`, ayrıntılar [findings.md](findings.md)):

- **Bayramlar en büyük etken:** Dini bayram günlerinde tüketim normal iş gününden ortalama **%31**, arifede **%17**, resmî tatillerde **%10** düşük.
- **Köprü etkisi:** Tatil listesinde olmayan olağandışı günlerin **16/18'i bir bayramın ±5 gün yakınında**. Tüketim normale bayramdan sonra ancak ~1 haftada dönüyor.
- **Asimetrik sıcaklık etkisi:** 24°C üstünde her +1°C günlük tüketimi **~29 GWh** artırıyor, 18°C altında her -1°C ise sadece **~7 GWh**. Isınmada doğalgaz, soğutmada klima (elektrik) kullanılıyor.
- **Gün içi ve haftalık desen:** Hafta içi 05:00 ile 11:00 arasında **%39** fark var. Pazar günü tüketim hafta içinden **%14** düşük.
- **Trend:** Yıllık tüketim 2024'te **+%5,7**, 2025'te **+%2,9** arttı. Rekor günlerin hepsi Temmuz 2025 sıcak hava dalgasında.

| Sıcaklık ve tüketim | Haftanın günü × saat |
|---|---|
| ![Sıcaklık ve tüketim](docs/images/temperature_vs_consumption.png) | ![Isı haritası](docs/images/heatmap_weekday_hour.png) |

## Power BI dashboard

Dört sayfa: yarının tahmini, tahmin ve gerçek değer, model başarısı (günlük MAPE trendi), analizler. Kurulum: [powerbi/README.md](powerbi/README.md).

<!-- Ekran görüntüleri eklenince aşağıdaki satırların başındaki ve sonundaki yorum işaretlerini kaldır:
![Yarının tahmini](powerbi/screenshots/01_yarin.png)
![Tahmin ve gerçek](powerbi/screenshots/02_tahmin_gercek.png)
![Model başarısı](powerbi/screenshots/03_model_basarisi.png)
![Analizler](powerbi/screenshots/04_analizler.png)
![Demo](powerbi/demo.gif)
-->

---

## Mimari

```mermaid
flowchart LR
    EPIAS[EPİAŞ Şeffaflık API] --> API
    OM[Open-Meteo] --> API
    subgraph Docker Compose
        API[".NET 10 API<br/>+ Hangfire günlük job"] -- "POST /predict" --> ML["FastAPI<br/>LightGBM modeli"]
        API --> DB[(PostgreSQL)]
    end
    PY["Python notebook'ları<br/>+ training/train.py"] --> DB
    PY -- "versiyonlu model" --> ML
    DB --> PBI[Power BI]
```

**Günlük akış** (Hangfire, her gün 14:00 Türkiye saati):
1. EPİAŞ'tan son gerçekleşen tüketimi çek ve kaydet
2. Dünün tahminini gerçekleşen değerle karşılaştır, MAPE'yi kaydet
3. Open-Meteo'dan yarının saatlik hava tahminini çek (5 şehir, nüfus ağırlıklı)
4. ML servisinden yarının 24 saatlik tahminini al
5. Tahmini model versiyonuyla birlikte kaydet

Her çalıştırma `job_runs` tablosuna yazılır. Başarısız olan job Hangfire tarafından 3 kez tekrar denenir. ML servisi çökerse job hata kaydıyla başarısız olur ve tahmin yazılmaz; yarım veri oluşmaz.

## Veri kaynakları

| Kaynak | Veri | Not |
|---|---|---|
| [EPİAŞ Şeffaflık Platformu](https://seffaflik.epias.com.tr) | Saatlik gerçek zamanlı tüketim, 2019 – bugün (69 bin saat) | Ücretsiz hesap, TGT token |
| [Open-Meteo](https://open-meteo.com) | İstanbul, Ankara, İzmir, Bursa, Antalya saatlik sıcaklık | API key gerekmiyor |
| [TÜİK ADNKS 2025](https://www.tuik.gov.tr) | Şehir nüfusları (sıcaklık ağırlıkları) | |
| Python `holidays` | Resmî tatiller, bayramlar, arife günleri | |

## Model

- **Problem:** Tahmin bugün öğleden sonra, yarının 24 saati için yapılıyor. EPİAŞ veriyi ~2 saat geriden yayınlıyor.
- **Veri sızıntısına karşı:** Lag'lerin hepsi **en az 48 saat** öncesi (yarının saat 15'i için bugünün saat 15'i bilinmiyor). Bu kural `tests/test_features.py` içinde otomatik test ediliyor.
- **Zamana göre bölme:** Train 2019–2024, validation 2025'in ilk yarısı, test Temmuz 2025 sonrası. Son model train + validation ile eğitildi; test setine **bir kez** bakıldı.
- **Feature'lar (19):** takvim, tatil türleri, bayrama kalan / bayramdan geçen gün, ısıtma ve soğutma sapması (18°C / 24°C), 48 ve 168 saatlik lag'ler, lag değerinin bayrama denk gelip gelmediği.
- **Hata analizi:** İlk model çok soğuk günlerde %6 düşük tahmin ediyordu (ağaçlar eğitimde görmediği aralığa çıkamıyor). İki teknik çözüm denendi ve işe yaramadı; 2019–2021 verisinin eklenmesi çözdü. Ayrıntılar `ml-service/notebooks/04_lightgbm.ipynb` içinde.
- **Feature importance:** Model en çok geçen haftanın aynı saatine dayanıyor. Ama permutation importance bayram günlerinde ölçülünce "bayrama kalan gün" feature'ı açık ara en kritik bilgi çıkıyor (bozulunca bayram MAPE'si +13,8 puan).

## Proje yapısı

```
sql/                 tablo, view ve analiz sorguları (01–08)
findings.md          analiz bulguları
ml-service/
  notebooks/         01 veri toplama · 02 SQL keşif analizi · 03 baseline · 04 LightGBM
  src/               veri çekme, feature engineering, metrikler, predictor
  training/train.py  versiyonlu model eğitimi
  app/main.py        FastAPI (/predict, /health, /model-info)
  tests/             pytest (sızıntı testleri dahil)
api/                 .NET 10 Clean Architecture (Domain, Application, Infrastructure, WebApi) + xUnit
powerbi/             dashboard rehberi, .pbix ve ekran görüntüleri
```

## Nasıl çalıştırılır

Gerekenler: Docker Desktop, Python 3.13 (veri yükleme ve eğitim için), ücretsiz bir EPİAŞ Şeffaflık hesabı.

```bash
# 1) ayarlar
cp .env.example .env          # EPİAŞ kullanıcı adı (e-posta) ve şifresini yaz

# 2) veritabanı (tablolar ve view'lar ilk açılışta otomatik oluşur)
docker compose up -d postgres

# 3) veri yükleme ve model eğitimi (Python)
cd ml-service
python -m venv .venv
source .venv/Scripts/activate      # Windows (Git Bash). Linux/macOS: source .venv/bin/activate
pip install -r requirements.txt
python -m src.data.load_all        # 2019 – dün: EPİAŞ, Open-Meteo, tatiller (~1 dk)
python -m training.train           # models/<versiyon>/ altına kaydeder
cd ..

# 4) bütün sistem
docker compose up -d --build

# 5) ilk tahmin ve dashboard geçmişi
curl -X POST http://localhost:8080/api/jobs/daily-run
curl -X POST "http://localhost:8080/api/jobs/backfill?from=2025-07-01&to=2026-11-25"
docker exec -i powerforecast-db psql -U powerforecast -d powerforecast < sql/08_powerbi_views.sql
```

| Adres | Ne |
|---|---|
| http://localhost:8000/docs | ML servisi (Swagger) — tahmini doğrudan deneyebilirsin |
| http://localhost:8080/api/forecasts/next-day | Yarının tahmini |
| http://localhost:8080/api/forecasts/compare?from=2026-11-01&to=2026-11-07 | Tahmin ve gerçek |
| http://localhost:8080/api/accuracy?from=2026-01-01&to=2026-11-25 | Günlük MAPE |
| http://localhost:8080/api/jobs/runs | Job geçmişi |

Testler: `cd ml-service && python -m pytest` · `cd api && dotnet test`

## Sınırlamalar

- **Sıcaklık:** Eğitimde **gerçekleşen** sıcaklık, canlı tahminde **hava tahmini** kullanılıyor. Hava tahmini hatası canlı performansı testtekinden biraz kötü yapabilir. Tablodaki test sonuçları ve dashboard'daki `backfill` tahminleri gerçekleşen sıcaklıkla yapıldı; `live` tahminler gerçek koşulları yansıtıyor ve ayrı raporlanıyor.
- **Bayram köprüleri:** Hükümetin ilan ettiği idari izin günleri `holidays` kütüphanesinde yok. Model bu etkiyi "bayrama uzaklık" feature'ıyla dolaylı olarak öğreniyor.
- **Trend ve uç değerler:** Ağaç modelleri eğitimde görmediği seviyelere çıkamıyor. Rekor sıcak veya soğuk günlerde ve tüketimin hızlı arttığı dönemlerde hafif düşük tahmin eğilimi var (test sapması ≈ -%1).
- **COVID dönemi** (2020–2021) eğitim verisinde var. Validation'da özel işlemin fark yaratmadığı görüldü, ama o dönemin bayramları normal bayramlara benzemiyor.
- **Veri:** EPİAŞ "gerçek zamanlı tüketim" verisi kullanılıyor. Sonradan kesinleşen uzlaştırma verisiyle küçük farklar olabilir.

## Teknolojiler
Python (pandas, LightGBM, FastAPI, pytest) · SQL / PostgreSQL · .NET 10 (ASP.NET Core, EF Core, Hangfire, Polly resilience, xUnit, Moq) · Power BI · Docker Compose · GitHub Actions
