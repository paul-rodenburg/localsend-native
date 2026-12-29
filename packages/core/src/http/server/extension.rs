//! Lets an application add its own JSON requests to the server, without
//! changing the LocalSend protocol.
//!
//! They live under `/api/localsend/native/v1/`, which other LocalSend devices
//! neither call nor answer (they respond with 404). The server only checks the
//! size and the JSON; everything else is up to the application.

use crate::http::server::common::collect_to_json::CollectToJson;
use crate::http::server::common::error::AppError;
use crate::http::server::common::query::parse_query;
use crate::http::server::common::response::{BoxedBody, JsonResponse};
use crate::http::server::{AppState, PeerIp, RequestClientInfo};
use hyper::body::Incoming;
use hyper::{Request, Response, StatusCode};
use std::collections::HashMap;
use std::sync::Arc;
use tokio::sync::{mpsc, oneshot};

pub const EXTENSION_PATH: &str = "/api/localsend/native/v1/";

/// Clipboard contents and lists of resumable files fit in here.
const BODY_LIMIT: usize = 8 * 1024 * 1024;

/// Decides whether a device may see this one: `register` and `info` answer
/// 404 otherwise. The argument is the fingerprint proven by the certificate of
/// the client, `None` without one.
pub type Visibility = Arc<dyn Fn(Option<&str>) -> bool + Send + Sync>;

#[derive(Clone)]
pub struct ExtensionConfig {
    /// Channel on which the requests arrive.
    pub request_tx: mpsc::Sender<ExtensionRequest>,

    pub visibility: Visibility,
}

#[derive(Debug)]
pub struct ExtensionRequest {
    pub ip: PeerIp,

    /// The fingerprint proven by the client certificate. Requests without a
    /// certificate are refused before they get here.
    pub fingerprint: String,

    /// The path below [`EXTENSION_PATH`].
    pub path: String,

    pub query: HashMap<String, String>,
    pub body: serde_json::Value,

    /// Channel for the status code and the body of the answer. Dropping it
    /// answers with 404.
    pub response_tx: oneshot::Sender<(u16, serde_json::Value)>,
}

pub(crate) async fn handle(
    req: Request<Incoming>,
    state: AppState,
    client_info: RequestClientInfo,
) -> Result<Response<BoxedBody>, AppError> {
    let not_found = || AppError::Status(StatusCode::NOT_FOUND);
    let config = state.extension.as_ref().ok_or_else(not_found)?;
    let fingerprint = client_info.proven_fingerprint().ok_or_else(not_found)?;
    let path = req.uri().path()[EXTENSION_PATH.len()..].to_string();
    let query = parse_query(req.uri().query());
    let body = req.into_body().collect_to_json(BODY_LIMIT).await?;
    let (response_tx, response_rx) = oneshot::channel();
    let request = ExtensionRequest {
        ip: client_info.ip,
        fingerprint,
        path,
        query,
        body,
        response_tx,
    };
    config
        .request_tx
        .send(request)
        .await
        .map_err(|_| not_found())?;
    let (status, body) = response_rx.await.map_err(|_| not_found())?;
    Ok(JsonResponse {
        status: StatusCode::from_u16(status).unwrap_or(StatusCode::INTERNAL_SERVER_ERROR),
        body,
    }
    .into_response())
}
