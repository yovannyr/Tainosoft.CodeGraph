import json
import unittest
from run_benchmark import parse_events

class EventTests(unittest.TestCase):
    def test_usage_and_unique_tool_events(self):
        item={"id":"t1","type":"mcp_tool_call","server":"tainosoft-codegraph"}
        events=[{"type":"item.completed","item":item},{"type":"item.completed","item":item},
                {"type":"turn.completed","usage":{"input_tokens":100,"output_tokens":20,"cached_input_tokens":40}}]
        result=parse_events(map(json.dumps,events))
        self.assertEqual(100,result["input_tokens"])
        self.assertEqual(20,result["output_tokens"])
        self.assertEqual(1,result["tool_calls"])
        self.assertEqual(1,result["graph_tool_calls"])
    def test_missing_usage_is_null_not_zero(self):
        result=parse_events(['{"type":"turn.failed"}'])
        self.assertIsNone(result["input_tokens"])
        self.assertIsNone(result["output_tokens"])
        self.assertTrue(result["turn_failed"])
