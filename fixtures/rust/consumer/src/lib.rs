pub fn result() -> i32 { codegraph_fixture::run() }
#[cfg(test)]
mod tests {
    #[test]
    fn result_matches() { assert_eq!(super::result(), 3); }
}
