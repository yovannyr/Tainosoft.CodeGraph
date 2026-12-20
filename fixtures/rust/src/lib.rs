pub mod calc;
pub fn run() -> i32 {
    use calc::{Calculator, Add};
    Calculator.add(1, 2)
}
#[cfg(feature = "extra")]
pub fn extra() -> i32 { run() + 1 }
#[cfg(test)]
mod tests {
    #[test]
    fn sums() { assert_eq!(super::run(), 3); }
}
