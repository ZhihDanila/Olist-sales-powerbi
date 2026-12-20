// Дополнительные цифры для выводов (тот же отбор, что и в модели).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

public static class OlistInsights
{
    static DateTime? D(string s) { DateTime d; if (string.IsNullOrWhiteSpace(s)) return null; return DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null; }
    static double N(string s) { return double.Parse(s.Trim(), CultureInfo.InvariantCulture); }
    static string P(double v) { return (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%"; }
    static string F(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }
    static void Add<K>(Dictionary<K, double> d, K k, double v) { d[k] = (d.ContainsKey(k) ? d[k] : 0) + v; }

    class Ord { public string Id, Cust, State, Region, Status; public DateTime Ts; public DateTime? Del, Est; public double? Score; public double Gmv, Fr; public HashSet<string> Cats = new HashSet<string>(); public HashSet<string> Sellers = new HashSet<string>(); }

    static string Region(string s)
    {
        if (new[] { "SP", "RJ", "MG", "ES" }.Contains(s)) return "Юго-Восток";
        if (new[] { "PR", "SC", "RS" }.Contains(s)) return "Юг";
        if (new[] { "DF", "GO", "MT", "MS" }.Contains(s)) return "Центро-Запад";
        if (new[] { "BA", "PE", "CE", "MA", "PB", "RN", "AL", "SE", "PI" }.Contains(s)) return "Северо-Восток";
        return "Север";
    }

    public static string Run(string raw)
    {
        var sb = new StringBuilder();
        var orders = Csv.Load(Path.Combine(raw, "olist_orders_dataset.csv"));
        var items = Csv.Load(Path.Combine(raw, "olist_order_items_dataset.csv"));
        var reviews = Csv.Load(Path.Combine(raw, "olist_order_reviews_dataset.csv"));
        var cust = Csv.Load(Path.Combine(raw, "olist_customers_dataset.csv"));
        var prod = Csv.Load(Path.Combine(raw, "olist_products_dataset.csv"));
        var tr = Csv.Load(Path.Combine(raw, "product_category_name_translation.csv"));
        var cs = new Dictionary<string, string>(); foreach (var r in cust.Rows) cs[r[0].Trim()] = r[cust.Col("customer_state")].Trim();
        var trMap = tr.Rows.ToDictionary(r => r[0].Trim(), r => r[1].Trim());
        var pc = new Dictionary<string, string>(); foreach (var r in prod.Rows) { var c = r[1].Trim(); pc[r[0].Trim()] = c == "" ? "(без категории)" : (trMap.ContainsKey(c) ? trMap[c] : c); }
        var rs = new Dictionary<string, List<double>>(); foreach (var r in reviews.Rows) { var id = r[1].Trim(); if (!rs.ContainsKey(id)) rs[id] = new List<double>(); rs[id].Add(N(r[2])); }

        var O = new Dictionary<string, Ord>();
        foreach (var r in orders.Rows)
        {
            var ts = D(r[orders.Col("order_purchase_timestamp")]).Value; if (ts < new DateTime(2017, 1, 1) || ts >= new DateTime(2018, 9, 1)) continue;
            var st = r[orders.Col("order_status")].Trim(); if (st == "canceled" || st == "unavailable") continue;
            var o = new Ord { Id = r[0].Trim(), Cust = r[1].Trim(), Status = st, Ts = ts, Del = D(r[orders.Col("order_delivered_customer_date")]), Est = D(r[orders.Col("order_estimated_delivery_date")]) };
            o.State = cs[o.Cust]; o.Region = Region(o.State); if (rs.ContainsKey(o.Id)) o.Score = rs[o.Id].Average(); O[o.Id] = o;
        }
        foreach (var r in items.Rows) { Ord o; if (!O.TryGetValue(r[0].Trim(), out o)) continue; o.Gmv += N(r[5]); o.Fr += N(r[6]); o.Cats.Add(pc[r[2].Trim()]); o.Sellers.Add(r[3].Trim()); }
        var all = O.Values.ToList();
        Func<Ord, bool> dl = o => o.Status == "delivered" && o.Del != null;
        Func<Ord, int> late = o => (o.Del.Value.Date - o.Est.Value.Date).Days > 0 ? 1 : 0;

        // месяцы
        sb.AppendLine("== Месяцы: GMV / заказы / %опозданий / оценка");
        foreach (var g in all.GroupBy(o => o.Ts.ToString("yyyy-MM")).OrderBy(g => g.Key))
        {
            var d = g.Where(dl).ToList();
            sb.AppendLine(g.Key + "  GMV " + F(g.Sum(o => o.Gmv), "N0") + "  заказов " + g.Count() + "  опозд " + P(d.Average(o => (double)late(o))) + "  оценка " + F(g.Where(o => o.Score != null).Average(o => o.Score.Value), "0.00") + "  чек " + F(g.Sum(o => o.Gmv) / g.Count(), "0.0"));
        }
        // дни ноября
        var nov = all.Where(o => o.Ts.Year == 2017 && o.Ts.Month == 11).GroupBy(o => o.Ts.Date).OrderByDescending(g => g.Sum(o => o.Gmv)).Take(5);
        foreach (var g in nov) sb.AppendLine("  день " + g.Key.ToString("dd.MM.yyyy") + " GMV " + F(g.Sum(o => o.Gmv), "N0") + " заказов " + g.Count());
        var daily2017 = all.Where(o => o.Ts >= new DateTime(2017, 10, 1) && o.Ts < new DateTime(2017, 11, 24)).GroupBy(o => o.Ts.Date).ToList();
        sb.AppendLine("  ср. день 01.10–23.11.2017: GMV " + F(daily2017.Average(g => g.Sum(o => o.Gmv)), "N0") + " заказов " + F(daily2017.Average(g => g.Count()), "0"));
        var dailyAll = all.GroupBy(o => o.Ts.Date).ToList();
        sb.AppendLine("  ср. день весь период: GMV " + F(dailyAll.Average(g => g.Sum(o => o.Gmv)), "N0"));

        // категории
        double gmv = all.Sum(o => o.Gmv);
        var catG = new Dictionary<string, double>(); var c17 = new Dictionary<string, double>(); var c18 = new Dictionary<string, double>();
        foreach (var r in items.Rows) { Ord o; if (!O.TryGetValue(r[0].Trim(), out o)) continue; var c = pc[r[2].Trim()]; var p = N(r[5]); Add(catG, c, p); if (o.Ts.Month <= 8) { if (o.Ts.Year == 2017) Add(c17, c, p); else Add(c18, c, p); } }
        sb.AppendLine("== Топ-15 категорий: GMV, доля, YoY янв-авг, оценка, %опозд, чек");
        foreach (var kv in catG.OrderByDescending(k => k.Value).Take(15))
        {
            var os = all.Where(o => o.Cats.Contains(kv.Key)).ToList();
            double a = c17.ContainsKey(kv.Key) ? c17[kv.Key] : 0, b = c18.ContainsKey(kv.Key) ? c18[kv.Key] : 0;
            sb.AppendLine(kv.Key + "  " + F(kv.Value, "N0") + "  " + P(kv.Value / gmv) + "  YoY " + (a > 0 ? P(b / a - 1) : "n/a") + "  оценка " + F(os.Where(o => o.Score != null).Average(o => o.Score.Value), "0.00") + "  опозд " + P(os.Where(dl).Average(o => (double)late(o))) + "  чек " + F(kv.Value / os.Count, "0"));
        }
        var cats = catG.OrderByDescending(k => k.Value).ToList(); double acc = 0; int n = 0; foreach (var kv in cats) { if (acc / gmv < 0.8) { n++; } acc += kv.Value; }
        sb.AppendLine("Категорий A: " + n + " из " + cats.Count + "; топ-15 доля " + P(cats.Take(15).Sum(k => k.Value) / gmv));

        // штаты / регионы
        sb.AppendLine("== Штаты: доля GMV, срок, %опозд, доля фрахта, оценка, заказов");
        foreach (var g in all.GroupBy(o => o.State).OrderByDescending(g => g.Sum(o => o.Gmv)))
        {
            var d = g.Where(dl).ToList();
            sb.AppendLine(g.Key + "  " + P(g.Sum(o => o.Gmv) / gmv) + "  срок " + F(d.Average(o => (o.Del.Value - o.Ts).TotalDays), "0.0") + "  опозд " + P(d.Average(o => (double)late(o))) + "  фрахт " + P(g.Sum(o => o.Fr) / (g.Sum(o => o.Fr) + g.Sum(o => o.Gmv))) + "  оценка " + F(g.Where(o => o.Score != null).Average(o => o.Score.Value), "0.00") + "  заказов " + g.Count());
        }
        sb.AppendLine("== Регионы");
        foreach (var g in all.GroupBy(o => o.Region).OrderByDescending(g => g.Sum(o => o.Gmv)))
        {
            var d = g.Where(dl).ToList();
            sb.AppendLine(g.Key + "  " + P(g.Sum(o => o.Gmv) / gmv) + "  срок " + F(d.Average(o => (o.Del.Value - o.Ts).TotalDays), "0.0") + "  опозд " + P(d.Average(o => (double)late(o))) + "  фрахт " + P(g.Sum(o => o.Fr) / (g.Sum(o => o.Fr) + g.Sum(o => o.Gmv))) + "  оценка " + F(g.Where(o => o.Score != null).Average(o => o.Score.Value), "0.00"));
        }
        // клиентский опыт
        var dd = all.Where(dl).ToList();
        Func<Ord, int> bucket = o => { int x = (o.Del.Value.Date - o.Est.Value.Date).Days; return x <= 0 ? 0 : x <= 3 ? 1 : x <= 7 ? 2 : 3; };
        sb.AppendLine("== Корзины: доля заказов, %низких(1-2), оценка");
        foreach (var g in dd.GroupBy(bucket).OrderBy(g => g.Key))
        {
            var sc = g.Where(o => o.Score != null).ToList();
            sb.AppendLine(g.Key + "  доля " + P(g.Count() / (double)dd.Count) + "  низких " + P(sc.Count(o => o.Score <= 2) / (double)sc.Count) + "  оценка " + F(sc.Average(o => o.Score.Value), "0.00") + "  n " + g.Count());
        }
        var scAll = all.Where(o => o.Score != null).ToList();
        sb.AppendLine("% низких всего " + P(scAll.Count(o => o.Score <= 2) / (double)scAll.Count) + "; оценка вовремя " + F(dd.Where(o => late(o) == 0 && o.Score != null).Average(o => o.Score.Value), "0.00") + "; с опозданием " + F(dd.Where(o => late(o) == 1 && o.Score != null).Average(o => o.Score.Value), "0.00"));
        sb.AppendLine("Доля опозданий 8+ среди опоздавших: " + P(dd.Count(o => bucket(o) == 3) / (double)dd.Count(o => late(o) == 1)));
        var nd = all.Where(o => !dl(o)).ToList();
        sb.AppendLine("Недоставленных: " + nd.Count + " оценка " + F(nd.Where(o => o.Score != null).Average(o => o.Score.Value), "0.00"));
        // заказы vs оценка 1 продавец vs несколько
        var multi = all.Where(o => o.Sellers.Count > 1 && o.Score != null).ToList();
        sb.AppendLine("Заказы с 2+ продавцами: " + multi.Count + " оценка " + F(multi.Average(o => o.Score.Value), "0.00"));
        return sb.ToString();
    }
}
