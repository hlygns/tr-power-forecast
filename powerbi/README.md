# Power BI Dashboard — Kurulum Rehberi

Bu klasöre `tr-power-forecast.pbix` dosyası, `screenshots/` klasörü ve demo GIF'i gelecek.
Rapor Power BI Desktop'ta (ücretsiz, Windows) elle oluşturulur. Veri tarafı hazır: her sayfanın kullanacağı view `sql/08_powerbi_views.sql` içinde.

## 0. Ön koşullar
1. Sistem çalışıyor olmalı: `docker compose up -d`
2. Power BI view'ları oluşturulmuş olmalı (API en az bir kez başladıktan sonra):
   ```
   docker exec -i powerforecast-db psql -U powerforecast -d powerforecast < sql/08_powerbi_views.sql
   ```
3. Grafiklerde geçmiş olsun diye backfill yapılmış olmalı (bir kez):
   ```
   curl -X POST "http://localhost:8080/api/jobs/backfill?from=2025-07-01&to=<dün>"
   ```

## 1. Veritabanına bağlanma
1. **Get Data → PostgreSQL database**
2. Server: `localhost:5432`, Database: `powerforecast`
3. **Data Connectivity mode: Import** (veri .pbix dosyasının içine girer, başkası açınca da görür)
4. Kullanıcı adı ve şifre: `.env` dosyasındaki `POSTGRES_USER` / `POSTGRES_PASSWORD` ("Database" sekmesinden)
5. Şu view'ları seç:
   - `pbi_next_day_forecast`, `pbi_forecast_vs_actual`, `pbi_daily_accuracy`
   - `pbi_holiday_effect`, `pbi_heatmap_dow_hour`, `v_daily_analysis`

Tablolar arasında ilişki kurmaya gerek yok; her sayfa kendi view'ını kullanıyor.

## 2. DAX ölçüleri (Modeling → New measure)
```DAX
-- pbi_forecast_vs_actual tablosunda
MAPE % = AVERAGE ( pbi_forecast_vs_actual[abs_error_pct] )

Gerçek (GWh) = DIVIDE ( SUM ( pbi_forecast_vs_actual[actual_mwh] ), 1000 )
Tahmin (GWh) = DIVIDE ( SUM ( pbi_forecast_vs_actual[predicted_mwh] ), 1000 )

-- pbi_daily_accuracy tablosunda
Ortalama Günlük MAPE % = AVERAGE ( pbi_daily_accuracy[mape] )

-- pbi_next_day_forecast tablosunda
Yarın Toplam (GWh) = DIVIDE ( SUM ( pbi_next_day_forecast[predicted_mwh] ), 1000 )
Yarın Zirve (MWh)  = MAX ( pbi_next_day_forecast[predicted_mwh] )
```

## 3. Sayfalar

### Sayfa 1 — Yarının Tahmini
| Görsel | Ayar |
|---|---|
| Line chart | X: `hour`, Y: `predicted_mwh` (pbi_next_day_forecast) |
| Card ×3 | `Yarın Toplam (GWh)`, `Yarın Zirve (MWh)`, `model_version` (First) |
| Card | `date_tr` (First), başlık "Tahmin edilen gün" |

### Sayfa 2 — Tahmin ve Gerçek
| Görsel | Ayar |
|---|---|
| Line chart | X: `ts_tr`, Y: `actual_mwh` ve `predicted_mwh` (Sum) |
| Slicer | `date_tr` → "Between" (son 7 / 30 gün seçilebilsin) |
| Slicer | `source` (live / backfill) |
| Card | `MAPE %` |

### Sayfa 3 — Model Başarısı
| Görsel | Ayar |
|---|---|
| Line chart | X: `date`, Y: `mape` (pbi_daily_accuracy) |
| Card | `Ortalama Günlük MAPE %` |
| Clustered bar | Y: `day_type`, X: `mape` (Average) → bayramlarda hata farkı |
| Text box | "Seasonal naive baseline: %4,65 → LightGBM: %2,07 (test dönemi)" |

### Sayfa 4 — Analizler
| Görsel | Ayar |
|---|---|
| Scatter chart | X: `temp_avg_c`, Y: `consumption_gwh`, Legend: `day_type` (v_daily_analysis, filtre: day_type = workday) |
| Clustered bar | Y: `day_type`, X: `diff_pct` (Average) (pbi_holiday_effect) |
| Matrix (ısı haritası) | Rows: `weekday`, Columns: `hour`, Values: `avg_mwh` → Format → Cell elements → Background color: On |

## 4. Kaydetme ve paylaşım
1. **File → Save as** → `powerbi/tr-power-forecast.pbix`
2. Her sayfanın ekran görüntüsünü `powerbi/screenshots/` klasörüne kaydet:
   `01_yarin.png`, `02_tahmin_gercek.png`, `03_model_basarisi.png`, `04_analizler.png`
   (ana README bu dosya adlarını kullanıyor)
3. Sayfalar arasında gezinen kısa bir GIF kaydet (ör. ScreenToGif, ücretsiz): `powerbi/demo.gif`

**Not:** Power BI kişisel hesapla herkese açık yayınlanamıyor (Publish to web iş hesabı ister). Bu yüzden `.pbix` + ekran görüntüleri + GIF repoya konur.
**Boyut:** Import modunda saatlik veri .pbix'i büyütebilir. GitHub tek dosyada 100 MB sınırı koyuyor; `pbi_forecast_vs_actual` ~12 bin satır olduğu için sorun olmaz.
