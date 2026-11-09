using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>小人的表情。名字描述的是"看起来什么样"，哪个状态用哪个表情由小人的状态代码决定。</summary>
public enum MinionExpression
{
    Calm,         // 平静微笑（友军待命、司机）
    Sneaky,       // 斜眼坏笑（追车）
    Surprised,    // 张嘴惊讶
    EvilGrin,     // 凶眼咧嘴（在车上偷金币）
    Gleeful,      // 闭眼大笑（得手逃跑）
    Greedy,       // 金币眼（看到金币、偷到手）
    Hit,          // 龇牙皱眉（被打中，短暂）
    Scared,       // 惊恐张嘴（被击飞、着火）
    Strained,     // 咬牙难受（减速）
    Dizzy,        // 螺旋眼（眩晕）
    DizzyScream,  // 螺旋眼惨叫（眩晕时被打）
    KnockedOut,   // 叉叉眼（被打倒）
    Happy,        // 大笑（庆祝、到终点）
    Wink,         // 眨一只眼笑（招安成功）
    Angry,        // 皱眉（友军干活、大块头）
    AngryShout,   // 凶眼大喊（冲撞）
    Sad,          // 难过（罢工）
    Crying,       // 流泪（欠薪）
    Cool,         // 墨镜（稀有肥羊挑衅）
}

/// <summary>
/// 表情 → 脸材质的对应表。每个表情有一张睁眼的脸，常驻的表情另配一张闭眼的脸用来眨眼（没配就不眨）。
/// 脸材质是素材包自带的 15 张，加上 Assets/Minions/Faces 里重组和新画的。
/// 由 MinionFaceBuilder（编辑器）生成，所有小人共用一份。
/// </summary>
[CreateAssetMenu(menuName = "Minions/Face Set")]
public class MinionFaceSet : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        public MinionExpression expression;
        public Material face;
        [Tooltip("闭眼版，用来眨眼；留空表示这个表情不眨眼。")]
        public Material blink;
    }

    public List<Entry> entries = new();

    Dictionary<MinionExpression, Entry> _map;

    public Entry Get(MinionExpression e)
    {
        if (_map == null)
        {
            _map = new Dictionary<MinionExpression, Entry>();
            foreach (var en in entries)
                _map[en.expression] = en;
        }
        return _map.TryGetValue(e, out var r) ? r : null;
    }

    void OnValidate() => _map = null;
}
