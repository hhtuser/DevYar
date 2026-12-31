using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;

namespace DevYar
{
    /// <summary>
    /// A local certificate authority, trusted once per Windows user, signs one certificate for all sites.
    /// Its name constraints limit it to localhost, so a stolen key cannot fake any real website.
    /// OpenSSL is used through the bundled PHP, so nothing else has to be installed.
    /// </summary>
    public static class Certificates
    {
        private const string Script = @"<?php
[, $dir, $caName, $newCa] = $argv;
$options = ['config' => $dir . '/openssl.cnf', 'private_key_bits' => 2048,
    'private_key_type' => OPENSSL_KEYTYPE_RSA, 'digest_alg' => 'sha256'];
function check($result) {
    if ($result !== false) return $result;
    while ($error = openssl_error_string()) fwrite(STDERR, $error . PHP_EOL);
    exit(1);
}
if ($newCa === '1') {
    $key = check(openssl_pkey_new($options));
    $csr = check(openssl_csr_new(['commonName' => $caName], $key, $options));
    $crt = check(openssl_csr_sign($csr, null, $key, 3650, $options + ['x509_extensions' => 'v3_ca'], random_int(1, PHP_INT_MAX)));
    check(openssl_pkey_export_to_file($key, $dir . '/ca.key', null, $options));
    check(openssl_x509_export_to_file($crt, $dir . '/ca.crt'));
}
$caCrt = check(file_get_contents($dir . '/ca.crt'));
$caKey = check(openssl_pkey_get_private(file_get_contents($dir . '/ca.key')));
$key = check(openssl_pkey_new($options));
$csr = check(openssl_csr_new(['commonName' => 'localhost'], $key, $options));
$crt = check(openssl_csr_sign($csr, $caCrt, $caKey, 397, $options + ['x509_extensions' => 'v3_leaf'], random_int(1, PHP_INT_MAX)));
check(openssl_pkey_export_to_file($key, $dir . '/site.key', null, $options));
check(openssl_x509_export_to_file($crt, $dir . '/site.crt'));
";

        /// <summary>Returns true when a new site certificate was issued.</summary>
        public static bool Ensure(string phpDir, string sslDir, IEnumerable<string> hosts)
        {
            Directory.CreateDirectory(sslDir);
            var caCrt = Path.Combine(sslDir, "ca.crt");
            var key = Path.Combine(sslDir, "site.key");
            var list = Path.Combine(sslDir, "hosts.txt");
            var names = string.Join(",", hosts.Select(h => "DNS:" + h).ToArray());

            var newCa = !File.Exists(Path.Combine(sslDir, "ca.key")) || Expiring(caCrt);
            var newLeaf = newCa || !File.Exists(key) || Expiring(Path.Combine(sslDir, "site.crt"))
                || !File.Exists(list) || File.ReadAllText(list) != names;
            if (!newLeaf) return false;

            File.WriteAllText(Path.Combine(sslDir, "openssl.cnf"), string.Join("\n", new[]
            {
                "[req]", "distinguished_name = dn",
                "[dn]",
                "[v3_ca]",
                "basicConstraints = critical,CA:TRUE,pathlen:0",
                "keyUsage = critical,keyCertSign,cRLSign",
                "subjectKeyIdentifier = hash",
                "nameConstraints = critical,permitted;DNS:localhost,permitted;IP:127.0.0.1/255.255.255.255",
                "[v3_leaf]",
                "basicConstraints = critical,CA:FALSE",
                "keyUsage = critical,digitalSignature,keyEncipherment",
                "extendedKeyUsage = serverAuth",
                "authorityKeyIdentifier = keyid",
                "subjectAltName = " + names,
                ""
            }));
            var script = Path.Combine(sslDir, "make-cert.php");
            File.WriteAllText(script, Script.Replace("\r\n", "\n"));

            Tools.Run(Path.Combine(phpDir, "php.exe"), "-n -d extension_dir=\"" + Path.Combine(phpDir, "ext") + "\" -d extension=openssl"
                + " \"" + script + "\" \"" + sslDir + "\" \"DevYar Local CA (" + Sites.Slug(Environment.MachineName) + ")\" " + (newCa ? "1" : "0"));
            File.WriteAllText(list, names);
            return true;
        }

        private static bool Expiring(string certificate)
        {
            return !File.Exists(certificate) || new X509Certificate2(certificate).NotAfter < DateTime.Now.AddDays(30);
        }

        /// <summary>Adds the local authority for the current user. Windows asks for confirmation once.</summary>
        /// <summary>Forgets the certificate authority again (Windows asks the user first).</summary>
        public static void Untrust(string sslDir)
        {
            var ca = new X509Certificate2(Path.Combine(sslDir, "ca.crt"));
            var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            try
            {
                foreach (var found in store.Certificates.Find(X509FindType.FindByThumbprint, ca.Thumbprint, false))
                    store.Remove(found);
            }
            finally
            {
                store.Close();
            }
        }

        public static void Trust(string sslDir)
        {
            var ca = new X509Certificate2(Path.Combine(sslDir, "ca.crt"));
            var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            try
            {
                if (store.Certificates.Find(X509FindType.FindByThumbprint, ca.Thumbprint, false).Count == 0)
                    store.Add(ca);
            }
            finally
            {
                store.Close();
            }
        }
    }
}
