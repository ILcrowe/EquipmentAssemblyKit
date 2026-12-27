namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>장비 어셈블러에 추가할 프로젝트별 편집 화면. 창을 닫을 때 Dispose를 호출한다.</summary>
    public interface IEquipmentProjectPage : System.IDisposable
    {
        string Title { get; }
        int Order { get; }
        void Draw();
    }

    /// <summary>전용 편집과 저장이 필요한 원본 경로. assetPath는 Assets/ 또는 Packages/로 시작한다.</summary>
    public interface IEquipmentProjectAssetScope
    {
        bool OwnsAsset(string assetPath);
    }
}
