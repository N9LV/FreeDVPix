using System.Security.Cryptography;
using System.Text;

static class SavedPassword
{
    static byte[] Context(string section,string address,string account)=>
        Encoding.UTF8.GetBytes(string.Join("\0","FreeDVSSTV",section,address,account));

    public static string Protect(string value,bool remember,string section,string address,string account){
        if(!remember || value.Length==0)return "";
        var bytes=Encoding.UTF8.GetBytes(value);
        try{return Convert.ToBase64String(ProtectedData.Protect(bytes,Context(section,address,account),DataProtectionScope.CurrentUser));}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }

    public static string Open(string encrypted,string section,string address,string account){
        if(string.IsNullOrEmpty(encrypted))return "";
        var bytes=ProtectedData.Unprotect(Convert.FromBase64String(encrypted),Context(section,address,account),DataProtectionScope.CurrentUser);
        try{return Encoding.UTF8.GetString(bytes);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
}
