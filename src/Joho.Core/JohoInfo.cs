namespace Joho;

/// <summary>플러그인 전체가 공유하는 이름과 버전.</summary>
public static class JohoInfo
{
    public const string Name = "JOHO";
    public const string Version = "0.1.0";

    /// <summary>3dm 안에 저장하는 데이터의 스키마 버전. 구조가 바뀌면 올린다.</summary>
    public const int SchemaVersion = 1;
}
