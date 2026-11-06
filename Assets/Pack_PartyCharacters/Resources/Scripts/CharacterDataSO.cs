using UnityEngine;

namespace CapsuleCharacter.EditorTools
{
    [CreateAssetMenu(fileName = "CharacterData", menuName = "Customizer/Character Data")]
    public class CharacterDataSO : ScriptableObject
    {
        public GameObject characterPrefab;
        public Material[] bodyMaterials;
        public Material[] faceMaterials;
        public GameObject[] hatPrefabs;
    }
}