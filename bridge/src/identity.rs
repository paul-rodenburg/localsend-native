//! `identity.pem`: the certificate and private key that identify this device.

use anyhow::Context;
use localsend::crypto::cert::{fingerprint_from_cert_der, generate_self_signed};
use std::io::Write;
use std::path::Path;

#[derive(Clone)]
pub struct Identity {
    pub certificate: String,
    pub key: String,
    pub fingerprint: String,
}

impl Identity {
    /// Loads the identity in `folder`, creating it on the first launch.
    pub fn load(folder: &Path) -> anyhow::Result<Self> {
        let path = folder.join("identity.pem");
        match std::fs::read_to_string(&path) {
            Ok(text) => Self::parse(&text).with_context(|| format!("Invalid {}", path.display())),
            Err(error) if error.kind() == std::io::ErrorKind::NotFound => {
                let created = generate_self_signed()?;
                std::fs::create_dir_all(folder)?;
                let mut options = std::fs::OpenOptions::new();
                options.write(true).create_new(true);
                // On Windows the folder of the user is already private.
                #[cfg(unix)]
                std::os::unix::fs::OpenOptionsExt::mode(&mut options, 0o600);
                options.open(&path)?.write_all(
                    format!("{}{}", created.certificate_pem, created.private_key_pem).as_bytes(),
                )?;
                Ok(Self {
                    certificate: created.certificate_pem,
                    key: created.private_key_pem,
                    fingerprint: created.fingerprint,
                })
            }
            Err(error) => Err(error).with_context(|| format!("Could not read {}", path.display())),
        }
    }

    fn parse(text: &str) -> anyhow::Result<Self> {
        let blocks = pem::parse_many(text)?;
        let find = |tag: &str| blocks.iter().find(|block| block.tag().ends_with(tag));
        let certificate = find("CERTIFICATE").context("The certificate is missing")?;
        let key = find("PRIVATE KEY").context("The private key is missing")?;
        Ok(Self {
            fingerprint: fingerprint_from_cert_der(certificate.contents()),
            certificate: pem::encode(certificate),
            key: pem::encode(key),
        })
    }
}
