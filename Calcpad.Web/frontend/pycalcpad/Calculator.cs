using Calcpad.Core;

namespace PyCalcpad
{
    public class Calculator
    {
        private readonly MathParser _parser;

        public Calculator(MathSettings settings) => _parser = new(settings.Clone());

        public string Eval(string code)
        {
            _parser.Parse(code);
            _parser.Calculate();
            _parser.SetVariable("ans", _parser.Real);
            return _parser.ResultAsString;
        }

        public string Run(string code)
        {
            _parser.Parse(code);
            _parser.Calculate();
            return _parser.ToString();
        }

        public void SetVariable(string name, double value) => _parser.SetVariable(name, value);
    }
}
