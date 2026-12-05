//! 用真实接口试一下：`cargo run -p nkuplay-bangumi --example bgm_check -- <条目编号>` 列出正片；
//! 设了环境变量 `BANGUMI_TOKEN` 时再读这个令牌的用户和“在看”。

use nkuplay_bangumi::{Client, CollectionType};

fn main() {
    let subject: i64 = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(495291);
    let token = std::env::var("BANGUMI_TOKEN").unwrap_or_default();
    let client = Client::new(token.clone());
    match client.episodes(subject) {
        Ok(episodes) => {
            let numbers: Vec<_> = episodes.iter().map(|e| (e.id, e.number())).collect();
            println!("episodes of {subject}: {numbers:?}");
        }
        Err(error) => println!("episodes: {error}"),
    }
    if token.is_empty() {
        return;
    }
    match client.me() {
        Ok(user) => {
            println!("me: {} ({})", user.nickname, user.username);
            match client.collections(&user.username, Some(CollectionType::Doing)) {
                Ok(list) => {
                    for item in list {
                        let title = item.subject.as_ref().map_or("", |s| s.title()).to_string();
                        println!("  {} {title} {}", item.subject_id, item.ep_status);
                    }
                }
                Err(error) => println!("collections: {error}"),
            }
        }
        Err(error) => println!("me: {error}"),
    }
}
