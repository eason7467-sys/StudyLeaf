using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyLeaf {
 sealed class CaptureHotkey : IEquatable<CaptureHotkey> {
  public const uint Alt=1,Ctrl=2,Shift=4,Win=8,NoRepeat=0x4000;
  public static readonly CaptureHotkey Default=new CaptureHotkey(Ctrl|Alt,0x53,"S");
  static readonly Dictionary<string,uint> MoreKeys=new Dictionary<string,uint>(StringComparer.OrdinalIgnoreCase){
   {"Space",0x20},{"Insert",0x2D},{"Home",0x24},{"End",0x23},{"PageUp",0x21},{"PageDown",0x22},{"Left",0x25},{"Up",0x26},{"Right",0x27},{"Down",0x28}
  };
  public readonly uint Modifiers,Key;
  readonly string keyName;
  CaptureHotkey(uint modifiers,uint key,string label){Modifiers=modifiers;Key=key;keyName=label;}
  public string Text{
   get{
    var words=new List<string>();
    if((Modifiers&Ctrl)!=0)words.Add("Ctrl");if((Modifiers&Alt)!=0)words.Add("Alt");if((Modifiers&Shift)!=0)words.Add("Shift");if((Modifiers&Win)!=0)words.Add("Win");
    words.Add(keyName);return String.Join("+",words);
   }
  }
  public override string ToString(){return Text;}
  public bool Equals(CaptureHotkey other){return other!=null&&other.Modifiers==Modifiers&&other.Key==Key;}
  public override bool Equals(object other){return Equals(other as CaptureHotkey);}
  public override int GetHashCode(){return unchecked((int)(Modifiers*257+Key));}
  public static CaptureHotkey FromSaved(string saved){CaptureHotkey value;string error;return TryParse(saved,out value,out error)?value:Default;}
  static uint WhichModifier(string token){
   switch(token.ToUpperInvariant()){
    case "CTRL":case "CONTROL":return Ctrl;
    case "ALT":return Alt;
    case "SHIFT":return Shift;
    case "WIN":case "WINDOWS":case "⊞":return Win;
    default:return 0;
   }
  }
  static bool TryKey(string token,out uint key,out string label){
   key=0;label=token.ToUpperInvariant();
   if(label.Length==1&&((label[0]>='A'&&label[0]<='Z')||(label[0]>='0'&&label[0]<='9'))){key=label[0];return true;}
   int f;
   if(label.Length>=2&&label[0]=='F'&&Int32.TryParse(label.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out f)&&f>=1&&f<=24){key=(uint)(0x70+f-1);label="F"+f;return true;}
   if(MoreKeys.TryGetValue(token,out key)){label=MoreKeys.Keys.First(k=>String.Equals(token,k,StringComparison.OrdinalIgnoreCase));return true;}
   return false;
  }
  public static bool TryParse(string input,out CaptureHotkey hotkey,out string error){
   hotkey=null;error=null;
   var text=(input??"").Trim().Replace('＋','+');
   if(text.Length==0){error="请输入组合键，例如 Ctrl+Shift+S。";return false;}
   if(text.Length>56){error="组合键太长。输入修饰键和一个主键即可。";return false;}
   uint mods=0,main=0;string label="";
   foreach(var raw in text.Split('+')){
    var part=raw.Trim();if(part.Length==0){error="使用加号连接各个键，例如 Ctrl+Shift+S。";return false;}
    var bit=WhichModifier(part);
    if(bit!=0){
     if((mods&bit)!=0){error="同一个修饰键只能写一次。";return false;}
     mods|=bit;
    }else{
     if(main!=0){error="只能使用一个主键。";return false;}
     if(!TryKey(part,out main,out label)){error="主键可用 A–Z、0–9、F1–F24 或 Space、方向键等。";return false;}
    }
   }
   if(main==0||(mods&(Ctrl|Alt|Win))==0){error="请用 Ctrl、Alt 或 Win 与一个主键组合。";return false;}
   if(mods==(Ctrl|Alt)&&main==0x56){error="Ctrl+Alt+V 已用于收取剪贴板图片，请换一个。";return false;}
   hotkey=new CaptureHotkey(mods,main,label);return true;
  }
 }

 sealed class CaptureShortcutBinding:IDisposable {
  const int FirstId=72,SecondId=73;
  readonly Func<int,uint,uint,bool> register;
  readonly Action<int> unregister;
  public CaptureHotkey Active{get;private set;}
  public int ActiveId{get;private set;}
  Change pending;
  bool disposed;
  public CaptureShortcutBinding(Func<int,uint,uint,bool> register,Action<int> unregister){this.register=register;this.unregister=unregister;}
  public bool Matches(int nativeId){return ActiveId!=0&&ActiveId==nativeId;}
  public bool TryStage(CaptureHotkey shortcut,out Change change){
   change=null;
   if(disposed||shortcut==null||pending!=null)return false;
   bool same=ActiveId!=0&&shortcut.Equals(Active);
   int proposal=same?ActiveId:ActiveId==FirstId?SecondId:FirstId;
   if(!same&&!register(proposal,shortcut.Modifiers|CaptureHotkey.NoRepeat,shortcut.Key))return false;
   pending=change=new Change(this,proposal,shortcut,!same);
   return true;
  }
  void Finish(Change token,bool save){
   if(pending!=token)return;
   pending=null;
   if(!token.Provisional)return;
   if(save){
    var old=ActiveId;ActiveId=token.NativeId;Active=token.Shortcut;
    if(old!=0)unregister(old);
   }else unregister(token.NativeId);
  }
  public void Dispose(){
   if(disposed)return;
   disposed=true;
   if(pending!=null)pending.Dispose();
   var old=ActiveId;ActiveId=0;Active=null;
   if(old!=0)unregister(old);
  }
  public sealed class Change:IDisposable {
   CaptureShortcutBinding owner;
   internal readonly int NativeId;
   internal readonly CaptureHotkey Shortcut;
   internal readonly bool Provisional;
   internal Change(CaptureShortcutBinding owner,int id,CaptureHotkey shortcut,bool provisional){this.owner=owner;NativeId=id;Shortcut=shortcut;Provisional=provisional;}
   public void Commit(){Complete(true);}
   public void Dispose(){Complete(false);}
   void Complete(bool save){var binding=owner;owner=null;if(binding!=null)binding.Finish(this,save);}
  }
 }
}
