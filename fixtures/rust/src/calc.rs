pub trait Add { fn add(&self, a: i32, b: i32) -> i32; }
pub struct Calculator;
impl Add for Calculator {
    fn add(&self, a: i32, b: i32) -> i32 { a + b }
}
