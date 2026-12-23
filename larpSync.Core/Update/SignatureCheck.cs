using System.Security.Cryptography;

namespace larpSync.Core.Update
{
    public static class SignatureCheck
    {
        private const string PublicKey = 
            @"-----BEGIN PUBLIC KEY-----
            MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEOlsR+fXCZ5uOrZuDoV94DdltQWec
            5pM5p8SG1vu74VQx/aK4HQq+2rJbGVb/P+j+74Y0ZjTL7yMcTgrSgosy/Q==
            -----END PUBLIC KEY-----";

        public static bool IsOurs(string file, string signatureFile)
        {
            if (!File.Exists(signatureFile))
            {
                return false;
            }
            byte[] signature = File.ReadAllBytes(signatureFile);

            using (ECDsa key = ECDsa.Create())
            {
                key.ImportFromPem(PublicKey);
                using (FileStream stream = File.OpenRead(file))
                {
                    return key.VerifyData(stream, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
                }
            }
        }
    }
}
