//受注を 顧客 × 状態 でまとめ、件数の多い 5 社を出す。
//2 つ目の軸を列にする (Show の第 2 引数 = 行にする軸の数)
void DetailLayoutDesign_OnAfterInitialization()
{
    var agg = new ModuleAggregator<Order>();
    agg.GroupBy(e => e.Customer);
    agg.GroupBy(e => e.Status);
    var count = agg.Count("件数");
    agg.OrderByMeasureDescending(count);
    agg.Limit(5);
    Orders.Show(agg, 1);
}
