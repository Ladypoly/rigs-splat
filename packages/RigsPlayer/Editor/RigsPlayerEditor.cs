using UnityEditor;
using UnityEngine;

namespace RigsV6.Editor
{
    [CustomEditor(typeof(RigsPlayer)),CanEditMultipleObjects]
    sealed class RigsPlayerEditor : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint()=>Application.isPlaying;
        public override void OnInspectorGUI(){
            string problem=RigsSetup.Problem();
            if(problem!=null){
                EditorGUILayout.HelpBox(problem,MessageType.Warning);
                if(GUILayout.Button("Add to URP renderer"))RigsSetup.AddToRenderers();
            }
            serializedObject.Update();
            var fixedQuality=serializedObject.FindProperty("quality").enumValueIndex==(int)RigsQuality.Fixed;
            var property=serializedObject.GetIterator();
            property.NextVisible(true); // the script field
            while(property.NextVisible(false)){
                using(new EditorGUI.DisabledScope(property.name=="visibleBudget"&&!fixedQuality))EditorGUILayout.PropertyField(property);
                if(property.name=="source"&&GUILayout.Button("Choose .rigs file...")){
                    string path=EditorUtility.OpenFilePanel("RIGS archive","","rigs");
                    if(path!="")property.stringValue=path;
                }
            }
            serializedObject.ApplyModifiedProperties();
            if(!Application.isPlaying||targets.Length!=1)return;
            var player=(RigsPlayer)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Status",player.Ready?$"Frame {player.Frame+1} of {player.FrameCount}":"No clip open");
            RigsScene.Quality=EditorGUILayout.Slider(new GUIContent("Performance to quality","RigsScene.Quality, for all players. Not saved: set it from your own settings menu."),RigsScene.Quality,0,1);
            if(player.Ready)EditorGUILayout.LabelField("Splat limit",player.Limit.ToString("N0"));
            if(player.Ready&&player.FrameCount>1){
                EditorGUI.BeginChangeCheck();
                int frame=EditorGUILayout.IntSlider("Seek",player.Frame,0,player.FrameCount-1);
                if(EditorGUI.EndChangeCheck())player.Seek(frame);
                if(GUILayout.Button(player.Playing?"Pause":"Play")){if(player.Playing)player.Pause();else player.Play();}
            }
        }
    }
}
