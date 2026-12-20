// Независимая сверка контрольных цифр кейса Olist (без Power BI).
// Запуск: scripts\verify_control_numbers.ps1
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

public class Csv
{
    public string[] Header;
    public List<string[]> Rows = new List<string[]>();
    Dictionary<string, int> idx = new Dictionary<string, int>();
    public int Col(string name) { return idx[name]; }

    public static Csv Load(string path)
    {
        var c = new Csv();
        string text = File.ReadAllText(path, Encoding.UTF8);
        var rows = Parse(text);
        c.Header = rows[0].Select(h => h.Trim()).ToArray();
        for (int i = 0; i < c.Header.Length; i++) if (c.Header[i] != "" && !c.idx.ContainsKey(c.Header[i])) c.idx[c.Header[i]] = i;
        for (int i = 1; i < rows.Count; i++) if (!(rows[i].Length == 1 && rows[i][0] == "")) c.Rows.Add(rows[i]);
        return c;
    }

    // RFC 4180: поля в кавычках могут содержать запятые, переводы строк и "" (экранированная кавычка)
    static List<string[]> Parse(string s)
    {
        var res = new List<string[]>();
        var row = new List<string>();
        var f = new StringBuilder();
        bool q = false; int i = 0, n = s.Length;
        while (i < n)
        {
            char ch = s[i];
            if (q)
            {
                if (ch == '"') { if (i + 1 < n && s[i + 1] == '"') { f.Append('"'); i += 2; continue; } q = false; i++; continue; }
                f.Append(ch); i++; continue;
            }
            if (ch == '"') { q = true; i++; continue; }
            if (ch == ',') { row.Add(f.ToString()); f.Clear(); i++; continue; }
            if (ch == '\r') { i++; continue; }
            if (ch == '\n') { row.Add(f.ToString()); f.Clear(); res.Add(row.ToArray()); row = new List<string>(); i++; continue; }
            f.Append(ch); i++;
        }
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); res.Add(row.ToArray()); }
        return res;
    }
}

public static class OlistCheck
{
    static DateTime? D(string s)
    {
        DateTime d;
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
        return null;
    }
    static double N(string s) { return double.Parse(s.Trim(), CultureInfo.InvariantCulture); }
    static string P(double v) { return (v * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%"; }
    static string F(double v, string fmt) { return v.ToString(fmt, CultureInfo.InvariantCulture); }

    public static string Run(string raw)
    {
        var sb = new StringBuilder();
        var orders = Csv.Load(Path.Combine(raw, "olist_orders_dataset.csv"));
        var items = Csv.Load(Path.Combine(raw, "olist_order_items_dataset.csv"));
        var reviews = Csv.Load(Path.Combine(raw, "olist_order_reviews_dataset.csv"));
        var cust = Csv.Load(Path.Combine(raw, "olist_customers_dataset.csv"));
        var prod = Csv.Load(Path.Combine(raw, "olist_products_dataset.csv"));
        var tr = Csv.Load(Path.Combine(raw, "product_category_name_translation.csv"));
        var pay = Csv.Load(Path.Combine(raw, "olist_order_payments_dataset.csv"));
        var sel = Csv.Load(Path.Combine(raw, "olist_sellers_dataset.csv"));

        sb.AppendLine("Строк: orders=" + orders.Rows.Count + " items=" + items.Rows.Count + " reviews=" + reviews.Rows.Count +
            " customers=" + cust.Rows.Count + " products=" + prod.Rows.Count + " payments=" + pay.Rows.Count + " sellers=" + sel.Rows.Count + " translation=" + tr.Rows.Count);
        sb.AppendLine("Колонки reviews: " + string.Join("|", reviews.Header));
        int badRev = reviews.Rows.Count(r => r.Length != reviews.Header.Length);
        sb.AppendLine("Строк reviews с нестандартным числом полей: " + badRev);

        var custUnique = new Dictionary<string, string>(); var custState = new Dictionary<string, string>();
        foreach (var r in cust.Rows) { custUnique[r[cust.Col("customer_id")]] = r[cust.Col("customer_unique_id")]; custState[r[cust.Col("customer_id")]] = r[cust.Col("customer_state")]; }
        var trMap = tr.Rows.ToDictionary(r => r[0].Trim(), r => r[1].Trim());
        var prodCat = new Dictionary<string, string>();
        foreach (var r in prod.Rows) { var c = r[prod.Col("product_category_name")].Trim(); prodCat[r[prod.Col("product_id")]] = c == "" ? "(без категории)" : (trMap.ContainsKey(c) ? trMap[c] : c); }

        DateTime p0 = new DateTime(2017, 1, 1), p1 = new DateTime(2018, 9, 1);
        var statusCount = new Dictionary<string, int>();
        var ok = new Dictionary<string, string[]>(); // реализованные заказы периода
        int oId = orders.Col("order_id"), oSt = orders.Col("order_status"), oTs = orders.Col("order_purchase_timestamp"), oC = orders.Col("customer_id");
        int oDel = orders.Col("order_delivered_customer_date"), oEst = orders.Col("order_estimated_delivery_date");
        foreach (var r in orders.Rows)
        {
            var ts = D(r[oTs]).Value; if (ts < p0 || ts >= p1) continue;
            var st = r[oSt].Trim(); statusCount[st] = (statusCount.ContainsKey(st) ? statusCount[st] : 0) + 1;
            if (st == "canceled" || st == "unavailable") continue;
            ok[r[oId].Trim()] = r;
        }
        sb.AppendLine("Статусы в периоде: " + string.Join(", ", statusCount.Select(kv => kv.Key + "=" + kv.Value)));
        sb.AppendLine("Реализованных заказов (все, включая без позиций): " + ok.Count);

        // GMV
        double gmv = 0, freight = 0; var ordWithItems = new HashSet<string>(); var sellerG = new Dictionary<string, double>(); var catG = new Dictionary<string, double>(); var stateG = new Dictionary<string, double>();
        double g17 = 0, g18 = 0; var monthG = new SortedDictionary<string, double>();
        int iO = items.Col("order_id"), iP = items.Col("price"), iF = items.Col("freight_value"), iS = items.Col("seller_id"), iPr = items.Col("product_id");
        foreach (var r in items.Rows)
        {
            string id = r[iO].Trim(); string[] o; if (!ok.TryGetValue(id, out o)) continue;
            double p = N(r[iP]); gmv += p; freight += N(r[iF]); ordWithItems.Add(id);
            string s = r[iS].Trim(); sellerG[s] = (sellerG.ContainsKey(s) ? sellerG[s] : 0) + p;
            string c = prodCat[r[iPr].Trim()]; catG[c] = (catG.ContainsKey(c) ? catG[c] : 0) + p;
            string stt = custState[o[oC].Trim()]; stateG[stt] = (stateG.ContainsKey(stt) ? stateG[stt] : 0) + p;
            var ts = D(o[oTs]).Value; string mk = ts.ToString("yyyy-MM");
            monthG[mk] = (monthG.ContainsKey(mk) ? monthG[mk] : 0) + p;
            if (ts.Month <= 8) { if (ts.Year == 2017) g17 += p; else g18 += p; }
        }
        sb.AppendLine("GMV = " + F(gmv, "N2") + "  (цель ≈ 13,45 млн)");
        sb.AppendLine("Заказов с позициями = " + ordWithItems.Count + "  (цель 97 910); без позиций: " + (ok.Count - ordWithItems.Count));
        sb.AppendLine("Средний чек (GMV / заказы с позициями) = " + F(gmv / ordWithItems.Count, "N2") + "; на все реализованные = " + F(gmv / ok.Count, "N2") + "  (цель ≈ 137,4)");
        sb.AppendLine("Доля фрахта = freight / (GMV+freight) = " + P(freight / (gmv + freight)) + "; freight/GMV = " + P(freight / gmv));

        // клиенты
        var custOrders = new Dictionary<string, int>();
        foreach (var id in ordWithItems) { var u = custUnique[ok[id][oC].Trim()]; custOrders[u] = (custOrders.ContainsKey(u) ? custOrders[u] : 0) + 1; }
        var custOrdersAll = new Dictionary<string, int>();
        foreach (var kv in ok) { var u = custUnique[kv.Value[oC].Trim()]; custOrdersAll[u] = (custOrdersAll.ContainsKey(u) ? custOrdersAll[u] : 0) + 1; }
        sb.AppendLine("Клиентов (unique_id, заказы с позициями) = " + custOrders.Count + "; по всем реализованным = " + custOrdersAll.Count + "  (цель 94 707)");
        sb.AppendLine("% повторных = " + P(custOrders.Count(kv => kv.Value >= 2) / (double)custOrders.Count) + " (" + custOrders.Count(kv => kv.Value >= 2) + ")  (цель ≈ 3,0%)");
        sb.AppendLine("Продавцов = " + sellerG.Count + "  (цель 3 029)");

        // оценки
        var revSum = new Dictionary<string, double>(); var revCnt = new Dictionary<string, int>();
        int rO = reviews.Col("order_id"), rS = reviews.Col("review_score"); int badScore = 0;
        foreach (var r in reviews.Rows)
        {
            if (r.Length <= rS) { badScore++; continue; }
            string id = r[rO].Trim(); double sc; if (!double.TryParse(r[rS].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out sc)) { badScore++; continue; }
            revSum[id] = (revSum.ContainsKey(id) ? revSum[id] : 0) + sc; revCnt[id] = (revCnt.ContainsKey(id) ? revCnt[id] : 0) + 1;
        }
        sb.AppendLine("Отзывов с нечитаемой оценкой: " + badScore + "; заказов с 2+ отзывами (по всему датасету): " + revCnt.Count(kv => kv.Value > 1));
        var ordScore = new Dictionary<string, double>();
        foreach (var id in ordWithItems) if (revCnt.ContainsKey(id)) ordScore[id] = revSum[id] / revCnt[id];
        sb.AppendLine("Средняя оценка (по заказам) = " + F(ordScore.Values.Average(), "0.000") + " на " + ordScore.Count + " заказах  (цель ≈ 4,10)");

        // доставка
        int deliv = 0, late = 0; double daysSum = 0;
        var bucketS = new double[4]; var bucketN = new int[4];
        foreach (var id in ordWithItems)
        {
            var o = ok[id]; var dd = D(o[oDel]); var est = D(o[oEst]); if (dd == null || est == null) continue;
            if (o[oSt].Trim() != "delivered") continue;
            deliv++;
            int lateDays = (dd.Value.Date - est.Value.Date).Days;
            if (lateDays > 0) late++;
            daysSum += (dd.Value - D(o[oTs]).Value).TotalDays;
            int b = lateDays <= 0 ? 0 : lateDays <= 3 ? 1 : lateDays <= 7 ? 2 : 3;
            if (ordScore.ContainsKey(id)) { bucketS[b] += ordScore[id]; bucketN[b]++; }
        }
        sb.AppendLine("Доставленных с датой = " + deliv + "; % опозданий = " + P(late / (double)deliv) + "  (цель ≈ 6,8%)");
        sb.AppendLine("Ср. срок доставки (покупка → доставка, дни) = " + F(daysSum / deliv, "0.00") + "  (цель ≈ 12,5)");
        string[] bn = { "вовремя", "1–3 дня", "4–7 дней", "8+ дней" };
        for (int b = 0; b < 4; b++) sb.AppendLine("  " + bn[b] + ": оценка " + F(bucketS[b] / bucketN[b], "0.00") + " (n=" + bucketN[b] + ")");

        sb.AppendLine("YoY янв–авг: 2017 = " + F(g17, "N0") + "; 2018 = " + F(g18, "N0") + "; рост = " + P(g18 / g17 - 1) + "  (цель 3,08 → 7,34 млн, +138%)");

        // ABC продавцов
        var sv = sellerG.Values.OrderByDescending(v => v).ToList(); double acc = 0; int a = 0;
        foreach (var v in sv) { acc += v; a++; if (acc / gmv >= 0.8) break; }
        int top10 = (int)Math.Ceiling(sv.Count * 0.10); double topSum = sv.Take(top10).Sum();
        sb.AppendLine("Продавцы группы A (до 80% накопл.) = " + a + " (" + P(a / (double)sv.Count) + ")  (цель 537, 17,7%)");
        acc = 0; int aBefore = 0; foreach (var v in sv) { if ((acc + v) / gmv <= 0.8) { aBefore++; acc += v; } else break; }
        sb.AppendLine("  вариант 'накопл. доля ≤ 80%' = " + aBefore);
        sb.AppendLine("Топ-10% продавцов (" + top10 + ") дают " + P(topSum / gmv) + "  (цель 67%)");

        var cats = catG.OrderByDescending(kv => kv.Value).ToList();
        sb.AppendLine("Категорий: " + cats.Count + "; топ-5: " + string.Join("; ", cats.Take(5).Select(kv => kv.Key + " " + F(kv.Value, "N0") + " (" + P(kv.Value / gmv) + ")")));
        acc = 0; int ca = 0; foreach (var kv in cats) { acc += kv.Value; ca++; if (acc / gmv >= 0.8) break; }
        sb.AppendLine("Категорий группы A = " + ca);
        sb.AppendLine("SP доля GMV = " + P(stateG["SP"] / gmv) + "; штатов: " + stateG.Count);
        sb.AppendLine("Месяцы: " + string.Join(" ", monthG.Select(kv => kv.Key + ":" + F(kv.Value / 1000, "N0") + "k")));
        return sb.ToString();
    }
}
