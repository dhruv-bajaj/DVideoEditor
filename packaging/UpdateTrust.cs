// Compiled into the editor and the standalone Windows update helper.
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace Luma {
    [DataContract]
    internal sealed class UpdateTrust {
        const string PublicKey="RUNTMSAAAAD8Gc0j/GcVDFBlnnHsdI+eu2N9oyVIRHVyoiL30y9PP2tO2qvwbw0aLnmInys011yiDdukXqE0fAPUnRDhrpfv";
        internal const string SetupName="DVideoEditor-Setup.exe";
        internal const int MaxManifest=8192;
        [DataMember(IsRequired=true)] public string Version="";
        [DataMember(IsRequired=true)] public long Size=0;
        [DataMember(IsRequired=true)] public string SHA256="";
        [DataMember(IsRequired=true)] public string Signature="";

        internal static string Tag(Version v){
            return "R"+(v.Minor==0?v.Major.ToString(CultureInfo.InvariantCulture):v.ToString(2));
        }
        internal static string Folder(Version v){
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DVideoEditor","Updates",Tag(v));
        }
        internal static UpdateTrust Read(byte[] bytes,Version expected){
            if(bytes.Length>MaxManifest)throw new InvalidDataException("Update manifest too large.");
            object parsed;
            using(var stream=new MemoryStream(bytes)){
                parsed=new DataContractJsonSerializer(typeof(UpdateTrust)).ReadObject(stream) ?? new object();
            }
            var data=parsed as UpdateTrust;
            if(data==null || data.Version!=Tag(expected) || data.Size<=0 || data.Size>1073741824 ||
               data.SHA256==null || data.SHA256.Length!=64 || data.Signature==null)
                throw new InvalidDataException("Invalid update metadata or version.");
            string payload="DVideoEditor win-x64\n"+data.Version+"\n"+SetupName+"\n"+
                data.Size.ToString(CultureInfo.InvariantCulture)+"\n"+data.SHA256+"\n";
            using(var key=CngKey.Import(Convert.FromBase64String(PublicKey),CngKeyBlobFormat.EccPublicBlob))
            using(var signer=new ECDsaCng(key)){
                signer.HashAlgorithm=CngAlgorithm.Sha256;
                if(!signer.VerifyData(Encoding.UTF8.GetBytes(payload),Convert.FromBase64String(data.Signature)))
                    throw new InvalidDataException("Update signature verification failed.");
            }
            return data;
        }
        internal bool Matches(Stream file){
            if(file.Length!=Size)return false;
            using(var hash=System.Security.Cryptography.SHA256.Create()){
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")==SHA256;
            }
        }
    }
}
