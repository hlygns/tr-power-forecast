# Keşif Analizi Bulguları

> Analiz dönemi: EPİAŞ gerçek zamanlı tüketim, 1 Ocak 2022 – 24 Kasım 2026, 42.936 saat.
> Veritabanında 2019'dan itibaren veri var (model için). 2020–2021 COVID nedeniyle bozuk olduğu için keşif analizleri 2022 sonrasına bakıyor (`v_hourly_analysis`, `v_daily_analysis`).
> Sıcaklık: Open-Meteo, 5 şehrin nüfus ağırlıklı ortalaması (TÜİK ADNKS 2025).
> Bütün sorgular `sql/` klasöründe, grafikler `ml-service/notebooks/02_kesif_analizi.ipynb` içinde.

## Veri kalitesi
- **Eksik saat yok:** 2019'dan bugüne beklenen 69.240 saatin hepsi mevcut, sıfır veya negatif değer yok, sıcaklıkta boş değer yok.
- **Aykırı değerler veri hatası değil, bayram:** Olağandışı saatlerin oranı (benzer normal günlerden %25'ten fazla sapma) dini bayramlarda **%67**, normal iş günlerinde **%0,02**.
- **Bayram köprüsü etkisi:** Tatil listesinde olmayan 18 olağandışı günün **16'sı bir bayramın ±5 gün yakınında**, en büyük düşüş **-%25** (Ramazan Bayramı 2024'ten sonraki Cumartesi).

## Günlük ve haftalık desen
- Hafta içi tüketim en düşük **05:00**'te (~32.400 MWh), en yüksek **11:00**'de (~45.100 MWh); fark **%39**.
- Hafta içi ortalamasına göre Cumartesi **%5**, Pazar **%14** düşük. Pazartesi de **%2** düşük.

## Mevsimsellik ve trend
- İki zirve var: **Temmuz–Ağustos** (soğutma) en yüksek, **Ocak–Şubat** (ısınma) ikinci. En düşük aylar Nisan–Mayıs ve Ekim.
- Yıllık tüketim 2022–2023'te yatay (~324 TWh), 2024'te **+%5,7**, 2025'te **+%2,9** (352,5 TWh).
- En yüksek 5 günün hepsi **Temmuz 2025** sıcak hava dalgasında (>1.220 GWh/gün). En düşük 5 günün hepsi **Ramazan Bayramı** (~570 GWh/gün). Aradaki fark **2,2 kat**.

## Bayram etkisi
Hafta içine denk gelen tatiller, ±3 hafta içindeki aynı günün normal değerleriyle karşılaştırıldı:

| Gün tipi | Ortalama fark | En büyük düşüş |
|---|---|---|
| Dini bayram | **-%31** | -%37 |
| Arife (yarım gün) | **-%17** | -%25 |
| Resmî tatil | **-%10** | -%22 |

- Her bayram döneminin ortalama düşüşü **%22 ile %35** arasında, yıldan yıla değişiyor.

## Sıcaklık ilişkisi
- İlişki **U şeklinde** ve asimetrik; en düşük tüketim **18–20°C**'de.
- **24°C üstünde** her +1°C, günlük tüketimi yaklaşık **+29 GWh** artırıyor (korelasyon 0,62).
- **18°C altında** her -1°C, günlük tüketimi yalnızca yaklaşık **+7 GWh** artırıyor (korelasyon -0,49).
- Sıcağa duyarlılık soğuğa duyarlılığın yaklaşık **4 katı**. Bu, ısınmada doğalgazın, soğutmada ise klimayla elektriğin kullanılmasıyla uyumlu.

## Model için çıkarımlar (Faz 2)
| Bulgu | Feature / karar |
|---|---|
| Güçlü gün içi ve haftalık desen | saat, haftanın günü, hafta sonu; 168 saat lag |
| Bayram, arife ve resmî tatil etkileri farklı | üç ayrı tatil feature'ı |
| Köprü etkisi | "bayrama uzaklık (gün)" feature'ı |
| Asimetrik U şekli | ısıtma sapması (18°C altı) ve soğutma sapması (24°C üstü) |
| Yıllık artış trendi | lag feature'lar; zamana göre train/test ayrımı |
| Bayram günleri az ama etkisi büyük | bayram günlerinde hata ayrıca raporlanacak |
