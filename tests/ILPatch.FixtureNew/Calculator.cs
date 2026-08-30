namespace ILPatch.Fixtures;

public static class Calculator
{
    public static int AddOne(int value) => value + 2;

    public static int ClampToZero(int value) => value < 0 ? 1 : value;

    public static int Overload(int value) => value;

    public static string Overload(string value) => value;
}
