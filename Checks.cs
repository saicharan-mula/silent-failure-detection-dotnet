static class Checks
{
    public static bool Violates(string rule, Entry[] orders, Entry[] payments,
                                int units, int quote, int list)
    {
        if (orders.Length != 1 || payments.Length != 1 || units != 1)
            return true;
        if (orders[0].Value != payments[0].Value) return true;
        if (rule == "agreement") return false;
        if (payments[0].Value != quote) return true;
        return rule == "policy" && quote != list * 9 / 10;
    }
}
